// Internal C helpers of libPolyglotteAudioMac (not part of the public ABI).
#ifndef PA_SUPPORT_H
#define PA_SUPPORT_H

#include <stdbool.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif


// Internal helpers (pgl_*): unexported from the dylib by the linker flag in Package.swift.

/// Lock-free gate protecting a callback (audio thread friendly).
/// - enter/leave bracket every invocation of a client callback;
/// - close() makes every later enter() fail;
/// - wait_idle() spins until no invocation is in flight.
/// Sequentially consistent atomics: once close() + wait_idle() returned, no callback runs or will run.
typedef struct pgl_gate pgl_gate;

pgl_gate *_Nullable pgl_gate_create(void);
void pgl_gate_destroy(pgl_gate *_Nullable gate);
bool pgl_gate_enter(pgl_gate *_Nonnull gate);
void pgl_gate_leave(pgl_gate *_Nonnull gate);
void pgl_gate_close(pgl_gate *_Nonnull gate);
bool pgl_gate_is_closed(pgl_gate *_Nonnull gate);
/// True when the calling thread is currently inside a callback bracketed by this gate.
bool pgl_gate_current_thread_inside(pgl_gate *_Nonnull gate);
/// Waits until no invocation is in flight. timeout_ms < 0 waits forever. Returns false on timeout.
bool pgl_gate_wait_idle(pgl_gate *_Nonnull gate, int32_t timeout_ms);
int32_t pgl_gate_inflight(pgl_gate *_Nonnull gate);

/// Thread-local last error message (truncated to 511 bytes).
void pgl_support_set_error(const char *_Nullable message);
void pgl_support_clear_error(void);
/// malloc'ed copy of the calling thread's last error, or NULL.
char *_Nullable pgl_support_copy_error(void);

/// proc_pidpath wrapper. Returns the length written, or <= 0 on failure.
int32_t pgl_support_proc_path(int32_t pid, char *_Nonnull buffer, uint32_t size);
/// Parent PID (proc_pidinfo PROC_PIDTBSDINFO), or -1.
int32_t pgl_support_parent_pid(int32_t pid);

#ifdef __cplusplus
}
#endif

#endif
