/*
 ============================================================================
 Name        : hev-task-stack.c
 Author      : Heiher <r@hev.cc>
 Copyright   : Copyright (c) 2026 everyone.
 Description :
 ============================================================================
 */

#include <stdint.h>

#include "sys/hev-sys-private.h"
#include "lib/misc/hev-compiler.h"

#include "hev-task-stack.h"

void
hev_task_stack_discard (uintptr_t start, void *sp)
{
    uintptr_t page_size = hev_sys_page_size ();
    uintptr_t end;

    start = ALIGN_UP (start, page_size);
    end = ALIGN_DOWN ((uintptr_t)sp, page_size);
    if (end > start)
        hev_sys_page_discard ((void *)start, end - start);
}
