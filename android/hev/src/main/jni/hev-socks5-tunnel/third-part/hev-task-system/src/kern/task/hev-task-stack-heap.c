/*
 ============================================================================
 Name        : hev-task-stack-heap.c
 Author      : hev <r@hev.cc>
 Copyright   : Copyright (c) 2020 - 2026 hev
 Description :
 ============================================================================
 */

#include <assert.h>
#include <stdint.h>

#include <hev-memory-allocator.h>

#include "lib/misc/hev-compiler.h"

#include "hev-task-stack.h"

#if CONFIG_STACK_BACKEND == STACK_HEAP

#ifdef ENABLE_STACK_OVERFLOW_DETECTION
#if CONFIG_STACK_OVERFLOW_DETECTION == 1
#define STACK_OVERFLOW_DETECTION_SIZE (4)
#elif CONFIG_STACK_OVERFLOW_DETECTION == 2
#define STACK_OVERFLOW_DETECTION_SIZE (4096)
#else
#define STACK_OVERFLOW_DETECTION_SIZE (8192)
#endif
#define STACK_OVERFLOW_DETECTION_TAG (0xdeadbeefu)
#else
#define STACK_OVERFLOW_DETECTION_SIZE (0)
#endif

static inline void
hev_task_stack_detection_mark (void *mem)
{
#ifdef ENABLE_STACK_OVERFLOW_DETECTION
    const unsigned int tag = STACK_OVERFLOW_DETECTION_TAG;
    const unsigned int tags = STACK_OVERFLOW_DETECTION_SIZE / sizeof (tag);
    unsigned int *tagp = mem;
    int i;

    for (i = 0; i < tags; i++)
        tagp[i] = tag;
#endif
}

static inline void
hev_task_stack_detection_check (void *mem)
{
#ifdef ENABLE_STACK_OVERFLOW_DETECTION
    const unsigned int tag = STACK_OVERFLOW_DETECTION_TAG;
    const unsigned int tags = STACK_OVERFLOW_DETECTION_SIZE / sizeof (tag);
    unsigned int *tagp = mem;
    int i;

    for (i = 0; i < tags; i++)
        assert (tagp[i] == tag);
#endif
}

void *
hev_task_stack_new (HevTaskStack *self, int size)
{
    void *mem;

    size += STACK_OVERFLOW_DETECTION_SIZE;
    mem = hev_malloc (size);
    if (!mem)
        return NULL;

    hev_task_stack_detection_mark (mem);
    self->mem = mem;

    return (void *)ALIGN_DOWN ((uintptr_t)mem + size, 16);
}

void
hev_task_stack_destroy (HevTaskStack *self)
{
    hev_task_stack_detection_check (self->mem);
    hev_free (self->mem);
}

void
hev_task_stack_release (HevTaskStack *self, void *sp)
{
    hev_task_stack_discard ((uintptr_t)hev_task_stack_get_base (self), sp);
}

void *
hev_task_stack_get_base (HevTaskStack *self)
{
    /* Skip the overflow detection tags. */
    return (char *)self->mem + STACK_OVERFLOW_DETECTION_SIZE;
}

#endif /* CONFIG_STACK_BACKEND == STACK_HEAP */
