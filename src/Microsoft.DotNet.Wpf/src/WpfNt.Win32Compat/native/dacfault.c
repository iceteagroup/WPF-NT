// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// WPF NT's Win32 compatibility layer, native side: faults in the .NET runtime's data access library (the DAC,
// libmscordaccore.so) become failed calls (docs/COMPATIBILITY.md, "In-process ClrMD"). Freestanding like
// win32compat.g.c: no C library, no headers; WpfNt.Win32Compat passes the functions of libc, libgcc and libstdc++ this
// needs (DacFaults.cs).
//
// Why: an application that inspects a running .NET process with ClrMD has the DAC read memory that changes while it
// is read. The DAC then follows pointers that are no longer what they were, and dereferences null. On Windows every
// DAC entry point catches that access violation (structured exception handling) and returns a failure. On Linux the
// same entry points catch C++ exceptions only: the null dereference is a SIGSEGV in native code, which the runtime of
// the inspecting process treats as fatal.
//
// How: a SIGSEGV handler in front of the runtime's. A fault whose stack is in the DAC is rewritten, in the signal's
// saved context, into a C++ exception thrown by the DAC function that was running: execution resumes in
// wpfnt_dacfault_throw as if a frame of the DAC had just called it, and it throws std::bad_alloc, which the DAC's entry
// points (EX_TRY/EX_CATCH) catch as they catch an allocation failure: they release the DAC's lock and return
// E_OUTOFMEMORY. Every other fault goes to the runtime's handler unchanged (null references in managed code are
// SIGSEGVs too).
//
// Which frame throws: the C++ unwinder ends the process (std::terminate) when it passes a function that has an
// exception table without an entry for the place it was at. Tables have entries for calls that may throw, not for the
// instruction that faulted, and not for calls of functions declared not to throw (memcpy). So the handler walks the
// DAC's frames (libgcc's unwinder, through the signal frame), reads their exception tables, and resumes in the
// innermost frame from which every frame up to one with a handler has an entry: the frames below it are dropped
// without their cleanups, as the compiler promised they had none to run there.
//
// Linux x64 and arm64 (glibc or musl). The arm64 code is compiled, not run yet. macOS reports faults as Mach
// exceptions and is not covered.

#if defined(__linux__) && (defined(__x86_64__) || defined(__aarch64__))

typedef unsigned long uptr;
typedef long sptr;

#define EXPORT __attribute__((visibility("default")))

// What WpfNt.Win32Compat resolves (DacFaults.cs keeps this layout).
struct dacfault_imports
{
    int (*sigaction)(int, const void*, void*);
    int (*dladdr)(const void*, void*);
    int (*unwind_backtrace)(int (*)(void*, void*), void*);
    uptr (*unwind_get_ip)(void*);
    uptr (*unwind_get_cfa)(void*);
    uptr (*unwind_get_gr)(void*, int);
    uptr (*unwind_get_lsda)(void*);
    uptr (*unwind_get_region_start)(void*);
    void* (*cxa_allocate_exception)(uptr);
    void (*cxa_throw)(void*, void*, void (*)(void*));
    void* bad_alloc_typeinfo;       // _ZTISt9bad_alloc
    void* bad_alloc_vtable;         // _ZTVSt9bad_alloc
    void (*bad_alloc_destructor)(void*); // _ZNSt9bad_allocD1Ev
    void* libc_function;            // any function of the C library (memcpy): faults in it with the DAC as caller count
};

// struct sigaction of glibc and musl (x64 and arm64).
struct k_sigaction
{
    void* handler;
    unsigned long mask[16];
    int flags;
    void (*restorer)(void);
};

struct dl_info
{
    const char* fname;
    void* fbase;
    const char* sname;
    void* saddr;
};

#define SIGSEGV 11
#define SA_SIGINFO 4

#if defined(__x86_64__)
// ucontext_t: uc_flags, uc_link, uc_stack (24 bytes), then mcontext_t's gregs.
#define UC_REG(uc, index) (((uptr*)((char*)(uc) + 40))[index])
#define UC_PC(uc) UC_REG(uc, 16)
#define UC_SP(uc) UC_REG(uc, 15)
#define SAVED_COUNT 6
static const unsigned char k_dwarf[SAVED_COUNT] = { 3, 6, 12, 13, 14, 15 };  // rbx, rbp, r12 to r15
static const unsigned char k_greg[SAVED_COUNT] = { 11, 10, 4, 5, 6, 7 };
#else
// ucontext_t: uc_flags, uc_link, uc_stack (24 bytes), uc_sigmask (128 bytes), then mcontext_t (aligned to 16):
// fault_address, regs[31], sp, pc, pstate.
#define UC_REG(uc, index) (((uptr*)((char*)(uc) + 184))[index])
#define UC_SP(uc) UC_REG(uc, 31)
#define UC_PC(uc) UC_REG(uc, 32)
#define SAVED_COUNT 11
static const unsigned char k_dwarf[SAVED_COUNT] = { 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29 };  // x19 to x28, fp
static const unsigned char k_greg[SAVED_COUNT] = { 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29 };
#endif

static struct dacfault_imports g_imports;
static struct k_sigaction g_previous;
static void* g_libc_base;
static volatile int g_installed;
static volatile long g_recovered;
static volatile long g_not_recovered;

// -- The exception tables (LSDA) of the Itanium C++ ABI ---------------------------------------------------------------

static uptr read_uleb(const unsigned char** p)
{
    uptr value = 0;
    int shift = 0;
    unsigned char byte;
    do
    {
        byte = *(*p)++;
        if (shift < 64)
        {
            value |= (uptr)(byte & 0x7f) << shift;
        }

        shift += 7;
    } while (byte & 0x80);
    return value;
}

// A value in a DW_EH_PE encoding (only its size and, for the forms used in call-site tables, its value matter here).
static int read_encoded(const unsigned char** p, unsigned char encoding, uptr* value)
{
    const unsigned char* q = *p;
    uptr v = 0;
    int size;
    switch (encoding & 0x0f)
    {
        case 0x01: *value = read_uleb(p); return 1;
        case 0x09: *value = read_uleb(p); return 1;  // sleb128: not used for offsets that matter here
        case 0x02: case 0x0a: size = 2; break;
        case 0x03: case 0x0b: size = 4; break;
        case 0x00: case 0x04: case 0x0c: size = 8; break;
        default: return 0;
    }

    for (int i = 0; i < size; i++)
    {
        v |= (uptr)q[i] << (8 * i);
    }

    *p = q + size;
    *value = v;
    return 1;
}

// Whether the exception table has a call-site entry for ip, and whether that entry has a handler (a catch).
static int lsda_covers(const unsigned char* lsda, uptr function_start, uptr ip, int* has_handler)
{
    const unsigned char* p = lsda;
    uptr ignored;
    unsigned char encoding = *p++;  // of the landing pad base
    if (encoding != 0xff && !read_encoded(&p, encoding, &ignored))
    {
        return 0;
    }

    encoding = *p++;  // of the type table
    if (encoding != 0xff)
    {
        read_uleb(&p);
    }

    encoding = *p++;  // of the call-site table
    uptr length = read_uleb(&p);
    const unsigned char* end = p + length;
    while (p < end)
    {
        uptr start, size, landing_pad;
        if (!read_encoded(&p, encoding, &start) || !read_encoded(&p, encoding, &size) || !read_encoded(&p, encoding, &landing_pad))
        {
            return 0;
        }

        uptr action = read_uleb(&p);
        if (ip < function_start + start)
        {
            return 0;  // the table is sorted
        }

        if (ip < function_start + start + size)
        {
            *has_handler = landing_pad != 0 && action != 0;
            return 1;
        }
    }

    return 0;
}

// -- The walk ---------------------------------------------------------------------------------------------------------

static int name_is_dac(const char* path)
{
    if (!path)
    {
        return 0;
    }

    const char* name = path;
    for (const char* c = path; *c; c++)
    {
        if (*c == '/')
        {
            name = c + 1;
        }
    }

    const char* expected = "libmscordaccore";
    while (*expected)
    {
        if (*name++ != *expected++)
        {
            return 0;
        }
    }

    return 1;
}

static int contains(const char* text, const char* word)
{
    for (; *text; text++)
    {
        const char* a = text;
        const char* b = word;
        while (*b && *a == *b)
        {
            a++;
            b++;
        }

        if (!*b)
        {
            return 1;
        }
    }

    return 0;
}

struct walk
{
    uptr fault_pc;
    void* dac_base;      // the DAC the frames must be in (null until the first DAC frame)
    int index;           // of the next frame, 0 = the frame that faulted; -1 before it
    int dac_frames;
    int done;
    // The frame to resume in: the innermost one from which every frame so far has a call-site entry.
    int candidate;
    int handler;         // a frame at or above the candidate catches
    uptr ip;
    uptr sp;
    uptr saved[SAVED_COUNT];
};

static int walk_frame(void* context, void* argument)
{
    struct walk* w = (struct walk*)argument;
    uptr ip = g_imports.unwind_get_ip(context);
    if (w->index < 0)
    {
        // The handler's own frames and the signal frame come first.
        if (ip != w->fault_pc)
        {
            return --w->index < -24 ? 5 : 0;
        }

        w->index = 0;
    }

    int index = w->index++;
    struct dl_info info;
    info.fbase = 0;
    info.fname = 0;
    int in_dac = g_imports.dladdr((void*)(index == 0 ? ip : ip - 1), &info) && info.fbase
        && (w->dac_base ? info.fbase == w->dac_base : name_is_dac(info.fname));
    if (!in_dac)
    {
        // The C library's memory functions fault for the DAC (memcpy from a null pointer): one frame, the innermost.
        if (index == 0 && info.fbase && info.fbase == g_libc_base
            && !(info.sname && (contains(info.sname, "alloc") || contains(info.sname, "free"))))
        {
            return 0;
        }

        w->done = 1;
        return 5;  // the DAC's caller (managed code): the walk ends
    }

    w->dac_base = info.fbase;
    w->dac_frames++;
    if (index == 0)
    {
        return 0;  // the instruction that faulted has no call-site entry: never the frame to resume in
    }

    uptr lsda = g_imports.unwind_get_lsda(context);
    int covered = 1, has_handler = 0;
    if (lsda)
    {
        covered = lsda_covers((const unsigned char*)lsda, g_imports.unwind_get_region_start(context), ip - 1, &has_handler);
    }

    if (!covered)
    {
        w->candidate = 0;
        w->handler = 0;
        return 0;
    }

    if (!w->candidate)
    {
        w->candidate = 1;
        w->handler = 0;
        w->ip = ip;
        w->sp = g_imports.unwind_get_cfa(context);
        for (int i = 0; i < SAVED_COUNT; i++)
        {
            w->saved[i] = g_imports.unwind_get_gr(context, k_dwarf[i]);
        }
    }

    w->handler |= has_handler;
    return w->index > 200 ? 5 : 0;
}

// Where a fault in the DAC resumes: called, as far as the unwinder can tell, by the DAC frame the handler chose.
static __attribute__((noreturn, noinline)) void wpfnt_dacfault_throw(void)
{
    // A std::bad_alloc: one pointer, its virtual table (the address point is two words into _ZTVSt9bad_alloc).
    void** exception = (void**)g_imports.cxa_allocate_exception(sizeof(void*));
    *exception = (void**)g_imports.bad_alloc_vtable + 2;
    g_imports.cxa_throw(exception, g_imports.bad_alloc_typeinfo, g_imports.bad_alloc_destructor);
    __builtin_trap();
}

static int recover(void* ucontext)
{
    uptr pc = UC_PC(ucontext);
    struct dl_info info;
    info.fbase = 0;
    info.fname = 0;
    if (!g_imports.dladdr((void*)pc, &info) || !info.fbase)
    {
        return 0;  // managed code (a NullReferenceException), or no module at all
    }

    if (!name_is_dac(info.fname) && info.fbase != g_libc_base)
    {
        return 0;
    }

    struct walk w;
    w.fault_pc = pc;
    w.dac_base = 0;
    w.index = -1;
    w.dac_frames = 0;
    w.done = 0;
    w.candidate = 0;
    w.handler = 0;
    g_imports.unwind_backtrace(walk_frame, &w);
    if (w.dac_frames == 0)
    {
        return 0;  // a fault in the C library without the DAC as its caller
    }

    if (!w.candidate || !w.handler)
    {
        __sync_fetch_and_add(&g_not_recovered, 1);
        return 0;
    }

    for (int i = 0; i < SAVED_COUNT; i++)
    {
        UC_REG(ucontext, k_greg[i]) = w.saved[i];
    }

#if defined(__x86_64__)
    // As after "call wpfnt_dacfault_throw" in the chosen frame: the return address on the stack.
    uptr sp = w.sp - sizeof(uptr);
    *(uptr*)sp = w.ip;
    UC_SP(ucontext) = sp;
#else
    UC_SP(ucontext) = w.sp;
    UC_REG(ucontext, 30) = w.ip;  // the link register
#endif
    UC_PC(ucontext) = (uptr)&wpfnt_dacfault_throw;
    __sync_fetch_and_add(&g_recovered, 1);
    return 1;
}

static void on_sigsegv(int signal, void* info, void* ucontext)
{
    if (recover(ucontext))
    {
        return;
    }

    // The runtime's handler (or whatever was installed before): null references in managed code, real crashes.
    if (g_previous.flags & SA_SIGINFO)
    {
        ((void (*)(int, void*, void*))g_previous.handler)(signal, info, ucontext);
    }
    else if ((uptr)g_previous.handler > 1)
    {
        ((void (*)(int))g_previous.handler)(signal);
    }
    else
    {
        // Default or ignored: put it back and return; the instruction faults again.
        g_imports.sigaction(SIGSEGV, &g_previous, 0);
    }
}

// Installs the handler. 0: installed (or already); 1: an import is missing; 2: sigaction failed.
EXPORT int wpfnt_dacfault_install(const struct dacfault_imports* imports)
{
    if (__sync_lock_test_and_set(&g_installed, 1))
    {
        return 0;
    }

    const void* const* slots = (const void* const*)imports;
    for (unsigned i = 0; i < sizeof(struct dacfault_imports) / sizeof(void*); i++)
    {
        if (!slots[i])
        {
            g_installed = 0;
            return 1;
        }
    }

    g_imports = *imports;
    struct dl_info info;
    info.fbase = 0;
    if (g_imports.dladdr(g_imports.libc_function, &info))
    {
        g_libc_base = info.fbase;
    }

    // The same mask and flags as the handler this one stands in front of (the runtime's: its alternate stack, SA_SIGINFO).
    struct k_sigaction action;
    if (g_imports.sigaction(SIGSEGV, 0, &g_previous) != 0)
    {
        g_installed = 0;
        return 2;
    }

    action = g_previous;
    action.handler = (void*)&on_sigsegv;
    action.flags |= SA_SIGINFO;
    if (g_imports.sigaction(SIGSEGV, &action, 0) != 0)
    {
        g_installed = 0;
        return 2;
    }

    return 0;
}

// Faults turned into failed calls (which = 0), and faults in the DAC that were left to crash (which = 1).
EXPORT long wpfnt_dacfault_count(int which)
{
    return which ? g_not_recovered : g_recovered;
}

#else

#define EXPORT __attribute__((visibility("default")))

EXPORT int wpfnt_dacfault_install(const void* imports)
{
    (void)imports;
    return 3;  // not on this platform
}

EXPORT long wpfnt_dacfault_count(int which)
{
    (void)which;
    return 0;
}

#endif
