/*
 ============================================================================
 Name        : hev-task-stack-mmap.c
 Author      : hev <r@hev.cc>
 Copyright   : Copyright (c) 2021 - 2026 hev
 Description :
 ============================================================================
 */

#include <stdint.h>

#include "sys/hev-sys-private.h"
#include "lib/misc/hev-compiler.h"

#include "hev-task-stack.h"

#if CONFIG_STACK_BACKEND == STACK_MMAP

void *
hev_task_stack_new (HevTaskStack *self, int size)
{
    int page_size = hev_sys_page_size ();
    void *mem;

    size = ALIGN_UP (size, page_size);
#ifdef ENABLE_STACK_OVERFLOW_DETECTION
    size += page_size;
#endif

    mem = hev_sys_page_map (size);
    if (!mem)
        return NULL;

#ifdef ENABLE_STACK_OVERFLOW_DETECTION
    if (hev_sys_page_guard (mem, page_size) < 0) {
        hev_sys_page_unmap (mem, size);
        return NULL;
    }
#endif

    self->mem = mem;
    self->size = size;

    return (char *)mem + size;
}

void
hev_task_stack_destroy (HevTaskStack *self)
{
    hev_sys_page_unmap (self->mem, self->size);
}

void
hev_task_stack_release (HevTaskStack *self, void *sp)
{
    uintptr_t start = (uintptr_t)self->mem;

#ifdef ENABLE_STACK_OVERFLOW_DETECTION
    start += hev_sys_page_size ();
#endif
    hev_task_stack_discard (start, sp);
}

void *
hev_task_stack_get_base (HevTaskStack *self)
{
    return self->mem;
}

#endif /* CONFIG_STACK_BACKEND == STACK_MMAP */
