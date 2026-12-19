#include "../include/mono_api.h"
#include "../include/hook.h"
#include "../include/elf_utils.h"
#include "../include/logger.h"

#include <switch.h>
#include <cstdio>
#include <cstring>
#include <cstdlib>

#define TAG "MonoHook"

// ─── Global Mono function table ───────────────────────────────────────────────

MonoFunctions g_mono = {};

// ─── Original function pointer (saved by hook_install) ────────────────────────

static fp_mono_jit_init_version s_orig_jit_init_version = nullptr;
static bool                      s_smapi_loaded           = false;

// ─── SMAPI assembly lookup ────────────────────────────────────────────────────
//
// Atmosphere's RomFS overlay makes the romfs path accessible inside the game
// process, but the standard SD path is the primary location because the
// package installs the managed assemblies under sdmc:/SMAPI/.
// NOTE: kept as explicit checks instead of a static pointer table so the
// module does not need dynamic relocations in a read-only segment.

static bool file_exists(const char* path) {
    FILE* f = fopen(path, "rb");
    if (!f)
        return false;
    fclose(f);
    return true;
}

static const char* find_smapi_assembly_path(void) {
    if (file_exists("sdmc:/SMAPI/SwitchSMAPI.dll"))
        return "sdmc:/SMAPI/SwitchSMAPI.dll";
    if (file_exists("romfs:/SMAPI/SwitchSMAPI.dll"))
        return "romfs:/SMAPI/SwitchSMAPI.dll";
    return nullptr;
}

// ─── ARM64 prologue signature for mono_jit_init_version ──────────────────────
//
// If Mono is statically linked and the export table is stripped, fall back to
// byte-pattern scanning. Mask byte 0xFF means wildcard, 0x00 means exact match.

static const u8 k_pat_jit_init_version[]  = { 0xFD, 0x7B, 0xBF, 0xA9, 0xFD, 0x03, 0x00, 0x91 };
static const u8 k_mask_jit_init_version[] = { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };

// ─── Symbol resolution ────────────────────────────────────────────────────────

#define RESOLVE_FIELD(base, field, sym_name, resolved)                            \
    do {                                                                          \
        if (!g_mono.field) {                                                      \
            uptr addr = elf_get_export((base), (sym_name));                       \
            if (addr) {                                                           \
                g_mono.field = reinterpret_cast<decltype(g_mono.field)>(addr);   \
                LOG_I(TAG, "Resolved %-45s @ 0x%016llX", (sym_name),              \
                      static_cast<unsigned long long>(addr));                     \
                ++(resolved);                                                     \
            }                                                                     \
        }                                                                         \
    } while (0)

static bool all_symbols_resolved(void) {
    return g_mono.jit_init_version &&
           g_mono.jit_init &&
           g_mono.jit_cleanup &&
           g_mono.domain_get &&
           g_mono.domain_set &&
           g_mono.domain_assembly_open &&
           g_mono.assembly_get_image &&
           g_mono.class_from_name &&
           g_mono.object_get_class &&
           g_mono.class_get_method_from_name &&
           g_mono.method_desc_search_in_class &&
           g_mono.method_desc_new &&
           g_mono.method_desc_free &&
           g_mono.runtime_invoke &&
           g_mono.object_new &&
           g_mono.runtime_object_init &&
           g_mono.string_new &&
           g_mono.string_to_utf8 &&
           g_mono.mono_free &&
           g_mono.array_new &&
           g_mono.thread_attach &&
           g_mono.thread_detach &&
           g_mono.object_to_string;
}

static int count_resolved_symbols(void) {
    int n = 0;
    if (g_mono.jit_init_version)            ++n;
    if (g_mono.jit_init)                    ++n;
    if (g_mono.jit_cleanup)                 ++n;
    if (g_mono.domain_get)                  ++n;
    if (g_mono.domain_set)                  ++n;
    if (g_mono.domain_assembly_open)        ++n;
    if (g_mono.assembly_get_image)          ++n;
    if (g_mono.class_from_name)             ++n;
    if (g_mono.object_get_class)            ++n;
    if (g_mono.class_get_method_from_name)  ++n;
    if (g_mono.method_desc_search_in_class) ++n;
    if (g_mono.method_desc_new)             ++n;
    if (g_mono.method_desc_free)            ++n;
    if (g_mono.runtime_invoke)              ++n;
    if (g_mono.object_new)                  ++n;
    if (g_mono.runtime_object_init)         ++n;
    if (g_mono.string_new)                  ++n;
    if (g_mono.string_to_utf8)              ++n;
    if (g_mono.mono_free)                   ++n;
    if (g_mono.array_new)                   ++n;
    if (g_mono.thread_attach)               ++n;
    if (g_mono.thread_detach)               ++n;
    if (g_mono.object_to_string)            ++n;
    return n;
}

int mono_hook_resolve(void) {
    ModuleInfo modules[MODULE_MAX];
    int mod_count = elf_enumerate_modules(modules);
    int resolved  = 0;

    // Try every loaded module until every symbol is resolved.
    for (int m = 0; m < mod_count && !all_symbols_resolved(); ++m) {
        uptr base = modules[m].base;

        RESOLVE_FIELD(base, jit_init_version,            "mono_jit_init_version",             resolved);
        RESOLVE_FIELD(base, jit_init,                    "mono_jit_init",                     resolved);
        RESOLVE_FIELD(base, jit_cleanup,                 "mono_jit_cleanup",                  resolved);
        RESOLVE_FIELD(base, domain_get,                  "mono_domain_get",                   resolved);
        RESOLVE_FIELD(base, domain_set,                  "mono_domain_set",                   resolved);
        RESOLVE_FIELD(base, domain_assembly_open,        "mono_domain_assembly_open",         resolved);
        RESOLVE_FIELD(base, assembly_get_image,          "mono_assembly_get_image",           resolved);
        RESOLVE_FIELD(base, class_from_name,             "mono_class_from_name",              resolved);
        RESOLVE_FIELD(base, object_get_class,            "mono_object_get_class",             resolved);
        RESOLVE_FIELD(base, class_get_method_from_name,  "mono_class_get_method_from_name",   resolved);
        RESOLVE_FIELD(base, method_desc_search_in_class, "mono_method_desc_search_in_class",  resolved);
        RESOLVE_FIELD(base, method_desc_new,             "mono_method_desc_new",              resolved);
        RESOLVE_FIELD(base, method_desc_free,            "mono_method_desc_free",             resolved);
        RESOLVE_FIELD(base, runtime_invoke,              "mono_runtime_invoke",               resolved);
        RESOLVE_FIELD(base, object_new,                  "mono_object_new",                   resolved);
        RESOLVE_FIELD(base, runtime_object_init,         "mono_runtime_object_init",          resolved);
        RESOLVE_FIELD(base, string_new,                  "mono_string_new",                   resolved);
        RESOLVE_FIELD(base, string_to_utf8,              "mono_string_to_utf8",               resolved);
        RESOLVE_FIELD(base, mono_free,                   "mono_free",                         resolved);
        RESOLVE_FIELD(base, array_new,                   "mono_array_new",                    resolved);
        RESOLVE_FIELD(base, thread_attach,               "mono_thread_attach",                resolved);
        RESOLVE_FIELD(base, thread_detach,               "mono_thread_detach",                resolved);
        RESOLVE_FIELD(base, object_to_string,            "mono_object_to_string",             resolved);
    }

    // Fall back to pattern scanning for the critical symbol if exports are stripped.
    if (!g_mono.jit_init_version) {
        LOG_W(TAG, "Export scan failed for mono_jit_init_version — trying pattern scan");
        for (int m = 0; m < mod_count; ++m) {
            uptr base = modules[m].base;
            uptr addr = elf_pattern_scan(base, modules[m].text_size,
                                         k_pat_jit_init_version,
                                         k_mask_jit_init_version,
                                         sizeof(k_pat_jit_init_version));
            if (addr) {
                g_mono.jit_init_version = reinterpret_cast<fp_mono_jit_init_version>(addr);
                LOG_I(TAG, "Pattern-found mono_jit_init_version @ 0x%016llX",
                      static_cast<unsigned long long>(addr));
                ++resolved;
                break;
            }
        }
    }

    resolved = count_resolved_symbols();
    LOG_I(TAG, "Resolved %d / 23 Mono symbols", resolved);
    return resolved;
}

#undef RESOLVE_FIELD

// ─── Our mono_jit_init_version hook ──────────────────────────────────────────

static MonoDomain* hook_mono_jit_init_version(const char* file,
                                               const char* runtime_version)
{
    LOG_I(TAG, "mono_jit_init_version intercepted (file=%s, runtime=%s)",
          file ? file : "(null)",
          runtime_version ? runtime_version : "(null)");

    if (!s_orig_jit_init_version)
        return nullptr;

    // Call the original to create the domain.
    MonoDomain* domain = s_orig_jit_init_version(file, runtime_version);

    if (domain && !s_smapi_loaded) {
        LOG_I(TAG, "MonoDomain created at 0x%016llX — loading Switch-SMAPI",
              static_cast<unsigned long long>(reinterpret_cast<uptr>(domain)));
        s_smapi_loaded = mono_load_smapi(domain);

        if (!s_smapi_loaded)
            LOG_E(TAG, "Failed to load Switch-SMAPI managed assembly");
    }

    return domain;
}

int mono_hook_install(void) {
    if (!g_mono.jit_init_version) {
        LOG_E(TAG, "Cannot install hook: mono_jit_init_version not resolved");
        return SMAPI_FAIL;
    }

    int rc = hook_install(
        reinterpret_cast<void*>(g_mono.jit_init_version),
        reinterpret_cast<void*>(&hook_mono_jit_init_version),
        reinterpret_cast<void**>(&s_orig_jit_init_version));

    if (SMAPI_SUCCEEDED(rc)) {
        LOG_I(TAG, "Hook installed on mono_jit_init_version");
    }
    return rc;
}

// ─── Load the managed SMAPI assembly and call its entry point ────────────────

bool mono_load_smapi(MonoDomain* domain) {
    if (!g_mono.domain_assembly_open ||
        !g_mono.assembly_get_image ||
        !g_mono.class_from_name ||
        !g_mono.class_get_method_from_name ||
        !g_mono.runtime_invoke)
    {
        LOG_E(TAG, "Critical Mono APIs not resolved — cannot load managed SMAPI");
        return false;
    }

    const char* smapi_path = find_smapi_assembly_path();
    if (!smapi_path) {
        LOG_E(TAG, "SwitchSMAPI.dll not found in any search path");
        return false;
    }
    LOG_I(TAG, "Found SwitchSMAPI.dll at: %s", smapi_path);

    MonoAssembly* asm_smapi = g_mono.domain_assembly_open(domain, smapi_path);
    if (!asm_smapi) {
        LOG_E(TAG, "mono_domain_assembly_open failed for: %s", smapi_path);
        return false;
    }
    LOG_I(TAG, "SwitchSMAPI assembly loaded");

    MonoImage* image = g_mono.assembly_get_image(asm_smapi);
    if (!image) {
        LOG_E(TAG, "mono_assembly_get_image returned null");
        return false;
    }

    MonoClass* klass = g_mono.class_from_name(image, "SwitchSMAPI.Core", "Program");
    if (!klass) {
        LOG_E(TAG, "Could not find class SwitchSMAPI.Core.Program");
        return false;
    }

    MonoMethod* method = g_mono.class_get_method_from_name(klass, "SmapiMain", 1);
    if (!method) {
        LOG_E(TAG, "Could not find method Program.SmapiMain(string[])");
        return false;
    }

    // Attach a Mono thread so we can call into managed code.
    MonoThread* thread = nullptr;
    if (g_mono.thread_attach)
        thread = g_mono.thread_attach(domain);

    // Program.SmapiMain ignores its argument; passing null avoids depending on
    // corlib string/array helpers that may not be exported by the runtime.
    void* invoke_args[1] = { nullptr };
    MonoObject* exc = nullptr;
    g_mono.runtime_invoke(method, nullptr, invoke_args, &exc);

    if (exc) {
        if (g_mono.object_to_string && g_mono.string_to_utf8) {
            MonoObject* exc2 = nullptr;
            MonoString* exc_str = reinterpret_cast<MonoString*>(g_mono.object_to_string(exc, &exc2));
            if (exc_str && !exc2) {
                char* msg = g_mono.string_to_utf8(exc_str);
                LOG_E(TAG, "SmapiMain threw exception: %s", msg ? msg : "(null)");
                if (msg && g_mono.mono_free)
                    g_mono.mono_free(msg);
            }
        } else {
            LOG_E(TAG, "SmapiMain threw an unhandled exception");
        }
        if (thread && g_mono.thread_detach)
            g_mono.thread_detach(thread);
        return false;
    }

    LOG_I(TAG, "SmapiMain returned successfully — mods are loaded");
    if (thread && g_mono.thread_detach)
        g_mono.thread_detach(thread);
    return true;
}

void mono_hook_on_domain_created(MonoDomain* domain) {
    (void)domain;
}
