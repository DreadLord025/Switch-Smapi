#pragma once

#include "types.h"

// ─── ARM64 trampoline hook system ────────────────────────────────────────────
//
// We use a 16-byte absolute-branch trampoline written at the start of the
// target function:
//
//   Offset  Bytes        ARM64 assembly
//   +0      50 00 00 58  LDR  X16, #8        ; load hook address from +8
//   +4      00 02 1F D6  BR   X16            ; tail-call (preserves LR)
//   +8      <8 bytes>    .quad <hook_fn_ptr> ; absolute hook function address
//
// The original 16 bytes at the target are copied into an executable stub
// followed by a second trampoline back to target + 16, so the hook handler can
// call the original function. Only position-independent prologues are
// supported; hook_install() refuses targets whose first four instructions use
// PC-relative addressing or branches.
//
// Code pages are patched through a temporary read/write alias obtained with
// svcMapProcessMemory (the target process handle comes from Mesosphere's
// InfoType_MesosphereCurrentProcess), because Horizon does not allow a process
// to make its own RX code pages writable in place.

#define HOOK_TRAMPOLINE_SIZE  16u

// Maximum simultaneously installed hooks
#define HOOK_MAX_SLOTS  16u

typedef struct {
    void*  target;                                 // Patched function address
    void*  hook;                                   // Our replacement function
    void*  trampoline;                             // Executable stub to call original
    uint8_t original_bytes[HOOK_TRAMPOLINE_SIZE];  // Saved original instructions
    bool   active;
} HookSlot;

// ─── Public API ───────────────────────────────────────────────────────────────

// Initialise the hook subsystem and resolve the current process handle.
int hook_init(void);

// Install a hook at |target|.
//   target   : address of the function to hook (8-byte aligned, relocatable prologue)
//   hook_fn  : address of our replacement handler
//   original : receives a pointer to a stub that calls the original function
// Returns SMAPI_OK on success, SMAPI_FAIL on error.
int hook_install(void* target, void* hook_fn, void** original);

// Remove a previously installed hook by its target address.
int hook_remove(void* target);

// Remove all active hooks (call before unloading the module).
void hook_remove_all(void);

// Flush the instruction cache for the given range so the CPU sees our writes.
void hook_flush_icache(void* addr, size_t size);
