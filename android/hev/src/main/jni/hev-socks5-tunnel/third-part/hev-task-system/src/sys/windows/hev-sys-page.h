/*
 ============================================================================
 Name        : hev-sys-page.h
 Author      : Heiher <r@hev.cc>
 Copyright   : Copyright (c) 2026 everyone.
 Description : Page mapped memory
 ============================================================================
 */

#ifndef __HEV_SYS_PAGE_H__
#define __HEV_SYS_PAGE_H__

#ifdef __cplusplus
extern "C" {
#endif

size_t hev_sys_page_size (void);

/*
 * Map @size bytes (a multiple of the page size) of zeroed, read-write and
 * private pages, usable as a task stack. Returns NULL on failure.
 */
static inline void *
hev_sys_page_map (size_t size)
{
    return VirtualAlloc (NULL, size, MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE);
}

static inline void
hev_sys_page_unmap (void *addr, size_t size)
{
    (void)size;
    VirtualFree (addr, 0, MEM_RELEASE);
}

/* Make the pages in [addr, addr + size) inaccessible. */
static inline int
hev_sys_page_guard (void *addr, size_t size)
{
    DWORD old;

    if (!VirtualProtect (addr, size, PAGE_NOACCESS, &old))
        return -1;

    return 0;
}

/*
 * Give the pages in [addr, addr + size) back to the OS but keep them
 * committed. The contents of the pages are undefined afterwards.
 */
void hev_sys_page_discard (void *addr, size_t size);

#ifdef __cplusplus
}
#endif

#endif /* __HEV_SYS_PAGE_H__ */
