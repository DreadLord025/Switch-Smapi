#include "../include/hook.h"
#include "../include/logger.h"

#include <switch.h>
#include <switch/arm/cache.h>
#include <cstring>

#define TAG "Hook"

// ─── ARM64 trampoline encoding ────────────────────────────────────────────────
//
// At the target function we write:
//
//   +0: LDR X16, #8    (0x58000050) — PC-relative load, 8 bytes forward
//   +4: BR  X16        (0xD61F0200) — tail branch (LR untouched)
//   +8: <8 bytes>      absolute address of the hook function
//
// The stub we execute to call the original holds:
//
//   +0: <saved first 16 bytes of target>
//   +16: LDR X16, #8
//   +20: BR  X16
//   +24: <absolute address of target + 16>
//
// The stub pool lives in the module's executable segment (section .text.*) so
// the kernel maps it RX. We write to it through a temporary RW alias just like
// any other code page.

static const u32 INSN_LDR_X16_8 = 0x58000050u;  // LDR X16, #8
static const u32 INSN_BR_X16    = 0xD61F0200u;  // BR X16

// ─── Trampoline pool (mapped RX by the loader) ────────────────────────────────

#define STUB_SIZE   64u
#define POOL_SIZE   PAGE_SIZE

__attribute__((section(".text.smapi_stub_pool"), aligned(PAGE_SIZE)))
static const u8 s_pool[POOL_SIZE] = {};

static bool s_pool_used[POOL_SIZE / STUB_SIZE];

// Hook slot table
static HookSlot s_slots[HOOK_MAX_SLOTS];
static u32      s_slot_count = 0;
static Mutex    s_mutex;
static bool     s_initialised = false;
static Handle   s_proc_handle = INVALID_HANDLE;

// ─── Current process handle (for svcMapProcessMemory) ────────────────────────

constexpr u32 kInfoTypeMesosphereCurrentProcess = 65001;

struct ProcessHandleRelay {
    Handle session;
};

static void process_handle_relay_main(void* arg) {
    Handle session = static_cast<Handle>(reinterpret_cast<uintptr_t>(arg));

    memset(armGetTls(), 0, 0x10);
    s32 index = 0;
    if (R_SUCCEEDED(svcReplyAndReceive(&index, &session, 1, INVALID_HANDLE, UINT64_MAX))) {
        s_proc_handle = static_cast<Handle>(reinterpret_cast<u32*>(armGetTls())[3]);
    }

    svcCloseHandle(session);
    svcExitThread();
    for (;;) { }
}

// Ask Mesosphere for our own process handle; if that is unavailable (older
// Atmosphere), relay it to ourselves over a local IPC session (exlaunch trick).
static Handle get_current_process_handle(void) {
    if (s_proc_handle != INVALID_HANDLE)
        return s_proc_handle;

    u64 handle = 0;
    Result rc = svcGetInfo(&handle, kInfoTypeMesosphereCurrentProcess, INVALID_HANDLE, 0);
    if (R_SUCCEEDED(rc) && handle != 0) {
        s_proc_handle = static_cast<Handle>(handle);
        return s_proc_handle;
    }

    // IPC fallback.
    alignas(PAGE_SIZE) static u8 s_relay_stack[0x1000];

    Handle server = INVALID_HANDLE;
    Handle client = INVALID_HANDLE;
    rc = svcCreateSession(&server, &client, 0, 0);
    if (R_FAILED(rc))
        return INVALID_HANDLE;

    s32 prio = 0x2C;
    svcGetThreadPriority(&prio, CUR_THREAD_HANDLE);
    u32 core = svcGetCurrentProcessorNumber();

    Handle thread = INVALID_HANDLE;
    rc = svcCreateThread(
        &thread,
        reinterpret_cast<void*>(&process_handle_relay_main),
        reinterpret_cast<void*>(static_cast<uintptr_t>(server)),
        s_relay_stack + sizeof(s_relay_stack),
        prio,
        static_cast<int>(core));
    if (R_FAILED(rc)) {
        svcCloseHandle(server);
        svcCloseHandle(client);
        return INVALID_HANDLE;
    }

    rc = svcStartThread(thread);
    if (R_SUCCEEDED(rc)) {
        const u32 message[4] = { 0x00000000u, 0x80000000u, 0x00000002u, 0xFFFF8001u /* CUR_PROCESS_HANDLE */ };
        memcpy(armGetTls(), message, sizeof(message));
        svcSendSyncRequest(client);
        svcWaitSynchronizationSingle(thread, UINT64_MAX);
    }

    svcCloseHandle(client);
    svcCloseHandle(thread);
    return s_proc_handle;
}

// ─── Code page writing through a temporary RW alias ──────────────────────────

static int write_code_bytes(void* dst, const void* src, size_t size) {
    if (!dst || !src || size == 0)
        return SMAPI_FAIL;

    Handle proc = get_current_process_handle();
    if (proc == INVALID_HANDLE) {
        LOG_E(TAG, "Cannot patch code: no process handle");
        return SMAPI_FAIL;
    }

    uptr page_start = PAGE_FLOOR(dst);
    uptr page_end   = PAGE_ALIGN(reinterpret_cast<uptr>(dst) + size);
    size_t len      = page_end - page_start;
    size_t offset   = reinterpret_cast<uptr>(dst) - page_start;

    virtmemLock();
    void* alias = virtmemFindAslr(len, 0);
    VirtmemReservation* reservation = nullptr;
    if (alias)
        reservation = virtmemAddReservation(alias, len);
    virtmemUnlock();

    if (!alias || !reservation) {
        LOG_E(TAG, "Could not reserve RW alias (%zu bytes)", len);
        return SMAPI_FAIL;
    }

    Result rc = svcMapProcessMemory(alias, proc, static_cast<u64>(page_start), len);
    if (R_FAILED(rc)) {
        virtmemLock();
        virtmemRemoveReservation(reservation);
        virtmemUnlock();
        LOG_E(TAG, "svcMapProcessMemory failed: 0x%08X", rc);
        return SMAPI_FAIL;
    }

    memcpy(static_cast<u8*>(alias) + offset, src, size);

    // Make the new instructions visible to the instruction fetch path.
    armDCacheFlush(alias, len);
    armICacheInvalidate(alias, len);
    armICacheInvalidate(reinterpret_cast<void*>(page_start), len);

    rc = svcUnmapProcessMemory(alias, proc, static_cast<u64>(page_start), len);
    virtmemLock();
    virtmemRemoveReservation(reservation);
    virtmemUnlock();

    if (R_FAILED(rc)) {
        LOG_E(TAG, "svcUnmapProcessMemory failed: 0x%08X", rc);
        return SMAPI_FAIL;
    }
    return SMAPI_OK;
}

void hook_flush_icache(void* addr, size_t size) {
    if (!addr || size == 0)
        return;
    armDCacheFlush(addr, size);
    armICacheInvalidate(addr, size);
}

// ─── Prologue validation ──────────────────────────────────────────────────────

static bool instruction_is_relocatable(u32 insn) {
    // B / BL
    if ((insn & 0x7C000000u) == 0x14000000u) return false;
    // B.cond
    if ((insn & 0xFF000010u) == 0x54000000u) return false;
    // CBZ / CBNZ
    if ((insn & 0x7E000000u) == 0x34000000u) return false;
    // TBZ / TBNZ
    if ((insn & 0x7E000000u) == 0x36000000u) return false;
    // ADR / ADRP
    if ((insn & 0x9F000000u) == 0x10000000u) return false;
    // LDR literal (integer / FP SIMD)
    if ((insn & 0x3B000000u) == 0x18000000u) return false;
    if ((insn & 0x3F000000u) == 0x1C000000u) return false;
    // BR / BRAA / BLR / RET family
    if ((insn & 0xFE000000u) == 0xD6000000u) return false;
    // SVC / HVC / SMC / BRK / HLT
    if ((insn & 0xFF000000u) == 0xD4000000u) return false;
    return true;
}

static bool prologue_is_relocatable(const void* target) {
    const u32* insns = static_cast<const u32*>(target);
    for (u32 i = 0; i < HOOK_TRAMPOLINE_SIZE / INSN_SIZE; ++i) {
        if (!instruction_is_relocatable(insns[i]))
            return false;
    }
    return true;
}

// ─── Pool allocation ──────────────────────────────────────────────────────────

static u8* alloc_stub(u32* out_index) {
    const u32 slots = POOL_SIZE / STUB_SIZE;
    for (u32 i = 0; i < slots; ++i) {
        if (!s_pool_used[i]) {
            s_pool_used[i] = true;
            if (out_index) *out_index = i;
            return const_cast<u8*>(s_pool) + i * STUB_SIZE;
        }
    }
    return nullptr;
}

static void free_stub(u8* stub) {
    uptr offset = reinterpret_cast<uptr>(stub) - reinterpret_cast<uptr>(s_pool);
    if (offset < POOL_SIZE && (offset % STUB_SIZE) == 0)
        s_pool_used[offset / STUB_SIZE] = false;
}

// ─── Trampoline encoding helper ──────────────────────────────────────────────

static void write_trampoline(u8* dst, u64 target_addr) {
    u32 insns[2] = { INSN_LDR_X16_8, INSN_BR_X16 };
    memcpy(dst, insns, sizeof(insns));
    memcpy(dst + 8, &target_addr, sizeof(target_addr));
}

// ─── Public API ───────────────────────────────────────────────────────────────

int hook_init(void) {
    mutexInit(&s_mutex);
    memset(s_slots, 0, sizeof(s_slots));
    memset(s_pool_used, 0, sizeof(s_pool_used));

    Handle proc = get_current_process_handle();
    if (proc == INVALID_HANDLE) {
        LOG_W(TAG, "Could not obtain current process handle — hook installation may fail");
    }

    s_initialised = true;
    LOG_I(TAG, "Hook system initialised (pool at 0x%016llX, %u slots, proc handle 0x%X)",
          static_cast<unsigned long long>(reinterpret_cast<uptr>(s_pool)),
          static_cast<unsigned>(POOL_SIZE / STUB_SIZE),
          static_cast<unsigned>(proc));
    return SMAPI_OK;
}

int hook_install(void* target, void* hook_fn, void** original) {
    if (!s_initialised || !target || !hook_fn)
        return SMAPI_FAIL;

    if ((reinterpret_cast<uptr>(target) & 7u) != 0) {
        LOG_E(TAG, "Refusing to hook 0x%016llX: target is not 8-byte aligned",
              static_cast<unsigned long long>(reinterpret_cast<uptr>(target)));
        return SMAPI_FAIL;
    }

    mutexLock(&s_mutex);

    // Reject duplicates.
    for (u32 i = 0; i < s_slot_count; ++i) {
        if (s_slots[i].active && s_slots[i].target == target) {
            LOG_W(TAG, "Hook already installed at 0x%016llX",
                  static_cast<unsigned long long>(reinterpret_cast<uptr>(target)));
            mutexUnlock(&s_mutex);
            return SMAPI_FAIL;
        }
    }

    if (s_slot_count >= HOOK_MAX_SLOTS) {
        LOG_E(TAG, "Hook slot table full");
        mutexUnlock(&s_mutex);
        return SMAPI_FAIL;
    }

    if (!prologue_is_relocatable(target)) {
        LOG_E(TAG, "Refusing to hook 0x%016llX: prologue contains PC-relative or branch instructions",
              static_cast<unsigned long long>(reinterpret_cast<uptr>(target)));
        mutexUnlock(&s_mutex);
        return SMAPI_FAIL;
    }

    u32 stub_index = 0;
    u8* stub = alloc_stub(&stub_index);
    if (!stub) {
        LOG_E(TAG, "Out of stub memory");
        mutexUnlock(&s_mutex);
        return SMAPI_FAIL;
    }

    // Build the original-call stub in a local buffer, then copy it into the
    // executable pool through the RW alias.
    u8 stub_image[STUB_SIZE] = {};
    memcpy(stub_image, target, HOOK_TRAMPOLINE_SIZE);
    u64 continue_addr = reinterpret_cast<u64>(target) + HOOK_TRAMPOLINE_SIZE;
    write_trampoline(stub_image + HOOK_TRAMPOLINE_SIZE, continue_addr);

    if (write_code_bytes(stub, stub_image, sizeof(stub_image)) != SMAPI_OK) {
        LOG_E(TAG, "Failed to write stub for hook at 0x%016llX",
              static_cast<unsigned long long>(reinterpret_cast<uptr>(target)));
        free_stub(stub);
        mutexUnlock(&s_mutex);
        return SMAPI_FAIL;
    }

    // Patch the target prologue.
    u8 hook_image[HOOK_TRAMPOLINE_SIZE];
    write_trampoline(hook_image, reinterpret_cast<u64>(hook_fn));
    if (write_code_bytes(target, hook_image, sizeof(hook_image)) != SMAPI_OK) {
        LOG_E(TAG, "Failed to patch hook target at 0x%016llX",
              static_cast<unsigned long long>(reinterpret_cast<uptr>(target)));
        free_stub(stub);
        mutexUnlock(&s_mutex);
        return SMAPI_FAIL;
    }

    HookSlot* slot = &s_slots[s_slot_count++];
    slot->target     = target;
    slot->hook       = hook_fn;
    slot->trampoline = stub;
    slot->active     = true;
    memcpy(slot->original_bytes, stub_image, HOOK_TRAMPOLINE_SIZE);

    if (original)
        *original = stub;

    LOG_I(TAG, "Installed hook: 0x%016llX -> 0x%016llX (stub 0x%016llX)",
          static_cast<unsigned long long>(reinterpret_cast<uptr>(target)),
          static_cast<unsigned long long>(reinterpret_cast<uptr>(hook_fn)),
          static_cast<unsigned long long>(reinterpret_cast<uptr>(stub)));
    mutexUnlock(&s_mutex);
    return SMAPI_OK;
}

int hook_remove(void* target) {
    if (!s_initialised)
        return SMAPI_FAIL;

    mutexLock(&s_mutex);

    for (u32 i = 0; i < s_slot_count; ++i) {
        HookSlot* slot = &s_slots[i];
        if (!slot->active || slot->target != target)
            continue;

        if (write_code_bytes(target, slot->original_bytes, HOOK_TRAMPOLINE_SIZE) == SMAPI_OK) {
            LOG_I(TAG, "Removed hook at 0x%016llX",
                  static_cast<unsigned long long>(reinterpret_cast<uptr>(target)));
        } else {
            LOG_E(TAG, "Failed to restore original bytes at 0x%016llX",
                  static_cast<unsigned long long>(reinterpret_cast<uptr>(target)));
        }

        free_stub(static_cast<u8*>(slot->trampoline));
        slot->active = false;

        mutexUnlock(&s_mutex);
        return SMAPI_OK;
    }

    LOG_W(TAG, "hook_remove: no hook found at 0x%016llX",
          static_cast<unsigned long long>(reinterpret_cast<uptr>(target)));
    mutexUnlock(&s_mutex);
    return SMAPI_FAIL;
}

void hook_remove_all(void) {
    if (!s_initialised)
        return;

    mutexLock(&s_mutex);
    for (u32 i = 0; i < s_slot_count; ++i) {
        HookSlot* slot = &s_slots[i];
        if (!slot->active)
            continue;

        if (write_code_bytes(slot->target, slot->original_bytes, HOOK_TRAMPOLINE_SIZE) != SMAPI_OK) {
            LOG_E(TAG, "Failed to restore original bytes at 0x%016llX",
                  static_cast<unsigned long long>(reinterpret_cast<uptr>(slot->target)));
        }

        free_stub(static_cast<u8*>(slot->trampoline));
        slot->active = false;
    }
    s_slot_count = 0;
    mutexUnlock(&s_mutex);
    LOG_I(TAG, "All hooks removed");
}
