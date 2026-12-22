/*
 ============================================================================
 Name        : hev-sys-page.h
 Author      : Heiher <r@hev.cc>
 Copyright   : Copyright (c) 2026 everyone.
 Description : Page mapped memory
 ============================================================================
 */

#ifndef __HEV_SYS_UNIX_PAGE_H__
#define __HEV_SYS_UNIX_PAGE_H__

#ifndef MAP_STACK
#define MAP_STACK (0)
#endif

/* MADV_FREE is lazy, only use it where MADV_DONTNEED doesn't drop pages. */
#if defined(MADV_FREE) && !defined(__linux__)
#define HEV_SYS_PAGE_MADV_DISCARD MADV_FREE
#elif defined(MADV_DONTNEED)
#define HEV_SYS_PAGE_MADV_DISCARD MADV_DONTNEED
#endif

static inline size_t
hev_sys_page_size (void)
{
    return getpagesize ();
}

/*
 * Map @size bytes (a multiple of the page size) of zeroed, read-write and
 * private pages, usable as a task stack. Returns NULL on failure.
 */
static inline void *
hev_sys_page_map (size_t size)
{
    void *addr;

    addr = mmap (NULL, size, PROT_READ | PROT_WRITE,
                 MAP_PRIVATE | MAP_ANON | MAP_STACK, -1, 0);
    if (addr == MAP_FAILED)
        return NULL;

    return addr;
}

static inline void
hev_sys_page_unmap (void *addr, size_t size)
{
    munmap (addr, size);
}

/* Make the pages in [addr, addr + size) inaccessible. */
static inline int
hev_sys_page_guard (void *addr, size_t size)
{
    return mprotect (addr, size, PROT_NONE);
}

/*
 * Give the pages in [addr, addr + size) back to the OS but keep them mapped.
 * The contents of the pages are undefined afterwards.
 */
static inline void
hev_sys_page_discard (void *addr, size_t size)
{
#ifdef HEV_SYS_PAGE_MADV_DISCARD
    madvise (addr, size, HEV_SYS_PAGE_MADV_DISCARD);
#endif
}

#endif /* __HEV_SYS_UNIX_PAGE_H__ */
