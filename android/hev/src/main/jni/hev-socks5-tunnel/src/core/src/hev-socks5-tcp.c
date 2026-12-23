/*
 ============================================================================
 Name        : hev-socks5-tcp.c
 Author      : Heiher <r@hev.cc>
 Copyright   : Copyright (c) 2021 hev
 Description : Socks5 TCP
 ============================================================================
 */

#include "hev-socks5.h"
#include "hev-socks5-misc-priv.h"
#include "hev-socks5-logger-priv.h"

#include "hev-socks5-tcp.h"

#define TCP_IDLE_SWAP_TIME 1000

typedef struct _HevSocks5TCPWait HevSocks5TCPWait;

struct _HevSocks5TCPWait
{
    HevSocks5 *base;
    int idle;
};

static int
tcp_splice_yielder (HevTaskYieldType type, void *data)
{
    HevSocks5TCPWait *wait = data;
    HevSocks5 *base = wait->base;
    int timeout = base->timeout;

    if (type == HEV_TASK_YIELD) {
        wait->idle = 0;
        return hev_socks5_task_io_yielder (type, base);
    }

    if (wait->idle) {
        wait->idle = 0;
        if (timeout == 0)
            return -1;

        hev_task_swap_out_stack ();
        if (timeout < 0) {
            hev_task_yield (HEV_TASK_WAITIO);
            return 0;
        }

        if (timeout > TCP_IDLE_SWAP_TIME)
            timeout -= TCP_IDLE_SWAP_TIME;
        if (hev_task_sleep (timeout) <= 0) {
            LOG_I ("%p io timeout", base);
            return -1;
        }
        return 0;
    }

    if (timeout >= 0 && timeout <= TCP_IDLE_SWAP_TIME)
        return hev_socks5_task_io_yielder (type, base);

    if (hev_task_sleep (TCP_IDLE_SWAP_TIME) == 0)
        wait->idle = 1;

    return 0;
}

static int
hev_socks5_tcp_splicer (HevSocks5TCP *self, int fd)
{
    HevTask *task = hev_task_self ();
    HevSocks5TCPWait wait;
    int cfd;
    int res;

    LOG_D ("%p socks5 tcp splicer", self);

    cfd = HEV_SOCKS5 (self)->fd;
    if (cfd < 0)
        return -1;

    res = hev_task_add_fd (task, fd, POLLIN | POLLOUT);
    if (res < 0)
        hev_task_mod_fd (task, fd, POLLIN | POLLOUT);

    /* Relay data as it arrives: when a message spans several relay writes,
     * Nagle combined with the peer's delayed ACK holds back its tail. */
    res = hev_socks5_socket_set_nodelay (cfd);
    if (res < 0)
        LOG_D ("%p socks5 tcp splicer nodelay fd %d", self, cfd);
    res = hev_socks5_socket_set_nodelay (fd);
    if (res < 0)
        LOG_D ("%p socks5 tcp splicer nodelay fd %d", self, fd);

    wait.base = HEV_SOCKS5 (self);
    wait.idle = 0;
    hev_task_io_splice (cfd, cfd, fd, fd, 8192, tcp_splice_yielder, &wait);

    return 0;
}

int
hev_socks5_tcp_splice (HevSocks5TCP *self, int fd)
{
    HevSocks5TCPIface *iface;

    iface = HEV_OBJECT_GET_IFACE (self, HEV_SOCKS5_TCP_TYPE);
    return iface->splicer (self, fd);
}

void *
hev_socks5_tcp_iface (void)
{
    static HevSocks5TCPIface type = {
        .splicer = hev_socks5_tcp_splicer,
    };

    return &type;
}
