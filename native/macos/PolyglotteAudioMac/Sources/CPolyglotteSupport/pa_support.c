#include "pa_support.h"

#include <libproc.h>
#include <sched.h>
#include <stdatomic.h>
#include <stdlib.h>
#include <string.h>
#include <sys/proc_info.h>
#include <time.h>
#include <unistd.h>

struct pgl_gate {
    _Atomic(int32_t) closed;
    _Atomic(int32_t) inflight;
};

#define PA_GATE_STACK 8
static _Thread_local pgl_gate *tl_stack[PA_GATE_STACK];
static _Thread_local int32_t tl_depth;

pgl_gate *pgl_gate_create(void) {
    pgl_gate *gate = calloc(1, sizeof(pgl_gate));
    if (gate == NULL) return NULL;
    atomic_init(&gate->closed, 0);
    atomic_init(&gate->inflight, 0);
    return gate;
}

void pgl_gate_destroy(pgl_gate *gate) { free(gate); }

bool pgl_gate_enter(pgl_gate *gate) {
    if (atomic_load(&gate->closed)) return false;
    atomic_fetch_add(&gate->inflight, 1);
    // Dekker-style re-check: either close() sees our increment, or we see its flag.
    if (atomic_load(&gate->closed)) {
        atomic_fetch_sub(&gate->inflight, 1);
        return false;
    }
    if (tl_depth < PA_GATE_STACK) tl_stack[tl_depth] = gate;
    tl_depth++;
    return true;
}

void pgl_gate_leave(pgl_gate *gate) {
    if (tl_depth > 0) {
        tl_depth--;
        if (tl_depth < PA_GATE_STACK) tl_stack[tl_depth] = NULL;
    }
    atomic_fetch_sub(&gate->inflight, 1);
}

void pgl_gate_close(pgl_gate *gate) { atomic_store(&gate->closed, 1); }

bool pgl_gate_is_closed(pgl_gate *gate) { return atomic_load(&gate->closed) != 0; }

bool pgl_gate_current_thread_inside(pgl_gate *gate) {
    int32_t depth = tl_depth < PA_GATE_STACK ? tl_depth : PA_GATE_STACK;
    for (int32_t i = 0; i < depth; i++) {
        if (tl_stack[i] == gate) return true;
    }
    return false;
}

int32_t pgl_gate_inflight(pgl_gate *gate) { return atomic_load(&gate->inflight); }

bool pgl_gate_wait_idle(pgl_gate *gate, int32_t timeout_ms) {
    struct timespec start;
    clock_gettime(CLOCK_MONOTONIC, &start);
    int32_t spins = 0;
    while (atomic_load(&gate->inflight) != 0) {
        if (spins++ < 64) {
            sched_yield();
            continue;
        }
        struct timespec now;
        clock_gettime(CLOCK_MONOTONIC, &now);
        int64_t elapsed = (int64_t)(now.tv_sec - start.tv_sec) * 1000 + (now.tv_nsec - start.tv_nsec) / 1000000;
        if (timeout_ms >= 0 && elapsed >= timeout_ms) return false;
        usleep(200);
    }
    return true;
}

static _Thread_local char tl_error[512];
static _Thread_local bool tl_has_error;

void pgl_support_set_error(const char *message) {
    if (message == NULL) {
        pgl_support_clear_error();
        return;
    }
    strlcpy(tl_error, message, sizeof(tl_error));
    tl_has_error = true;
}

void pgl_support_clear_error(void) {
    tl_error[0] = '\0';
    tl_has_error = false;
}

char *pgl_support_copy_error(void) {
    if (!tl_has_error) return NULL;
    return strdup(tl_error);
}

int32_t pgl_support_proc_path(int32_t pid, char *buffer, uint32_t size) {
    if (pid <= 0 || size == 0) return -1;
    return proc_pidpath(pid, buffer, size);
}

int32_t pgl_support_parent_pid(int32_t pid) {
    if (pid <= 0) return -1;
    struct proc_bsdinfo info;
    int written = proc_pidinfo(pid, PROC_PIDTBSDINFO, 0, &info, (int)sizeof(info));
    if (written != (int)sizeof(info)) return -1;
    return (int32_t)info.pbi_ppid;
}
