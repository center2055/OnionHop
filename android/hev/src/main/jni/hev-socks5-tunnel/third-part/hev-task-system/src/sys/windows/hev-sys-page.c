/*
 ============================================================================
 Name        : hev-sys-page.c
 Author      : Heiher <r@hev.cc>
 Copyright   : Copyright (c) 2026 everyone.
 Description : Page mapped memory
 ============================================================================
 */

#if defined(_WIN32)

#define HEV_SYS_RAW
#include "sys/hev-sys-private.h"

typedef DWORD (WINAPI *DiscardVirtualMemoryFunc) (PVOID, SIZE_T);

static size_t page_size;
static DiscardVirtualMemoryFunc discard_func;
static INIT_ONCE discard_once = INIT_ONCE_STATIC_INIT;

size_t
hev_sys_page_size (void)
{
    if (!page_size) {
        SYSTEM_INFO info;

        GetSystemInfo (&info);
        page_size = info.dwPageSize;
    }

    return page_size;
}

static BOOL CALLBACK
discard_init (PINIT_ONCE once, PVOID param, PVOID *ctx)
{
    HMODULE mod = GetModuleHandleW (L"kernel32.dll");

    /* Windows 8.1 and later. */
    if (mod)
        discard_func = (DiscardVirtualMemoryFunc)(void (*) (
            void))GetProcAddress (mod, "DiscardVirtualMemory");

    return TRUE;
}

void
hev_sys_page_discard (void *addr, size_t size)
{
    InitOnceExecuteOnce (&discard_once, discard_init, NULL, NULL);

    /* Drops the pages at once, like MADV_DONTNEED. */
    if (discard_func && discard_func (addr, size) == ERROR_SUCCESS)
        return;

    /* Drops the pages lazily under memory pressure, like MADV_FREE. */
    VirtualAlloc (addr, size, MEM_RESET, PAGE_READWRITE);
}

#endif /* defined(_WIN32) */
