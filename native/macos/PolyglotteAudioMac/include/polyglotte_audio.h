/*
 * polyglotte_audio.h — C ABI of libPolyglotteAudioMac.dylib (macOS 14.2+, arm64).
 *
 * Native services for Polyglotte.Platform.Mac (P/Invoke): Core Audio devices, microphone capture,
 * output to a chosen device, capture of one application's audio through a Core Audio process tap,
 * Keychain storage and global hotkeys.
 *
 * ABI version: 4 (see pa_abi_version). Version 4 adds pa_tap_open_bundle_prefix_ex and its
 * PA_TAP_OPTION_* flags (muting the tapped processes); nothing else changed since version 3, which
 * added "transportType" and "subDeviceUids" to pa_devices_json. The library is written in Swift; every function below is a
 * plain C symbol (@_cdecl).
 *
 * ---------------------------------------------------------------------------------------------
 * General rules
 * ---------------------------------------------------------------------------------------------
 * - Audio is always float32, interleaved, with the sample rate and channel count passed explicitly.
 * - Strings passed in are UTF-8, NUL-terminated, owned by the caller and only read during the call.
 * - Strings returned (char*) are malloc'ed UTF-8; the caller frees them with pa_free.
 * - Handles (pa_handle) are opaque, never reused integers. Every *_close accepts NULL, an unknown,
 *   a stale or an already-closed handle, and a handle of another kind: all are harmless no-ops
 *   returning PA_OK.
 * - No function throws, aborts or exits; failures are reported through return values, out
 *   parameters and pa_last_error.
 * - Callbacks receive the `ctx` pointer given at registration unchanged. The function pointers
 *   must stay valid until close. Callbacks must not throw across the boundary (for .NET: catch
 *   everything in the [UnmanagedCallersOnly] method).
 *
 * Close contract (every *_close, pa_hotkey_unregister, pa_set_devices_changed_callback):
 *   returns PA_OK                once no callback of that registration is running nor will ever
 *                                run again: the ctx may be freed.
 *   returns PA_CLOSE_DEFERRED    when called from inside one of that registration's own callbacks:
 *                                no new callback starts, the teardown finishes on a background
 *                                thread. Other callbacks of the handle may still be finishing:
 *                                keep the ctx alive (in practice: forever, or do not close from
 *                                callbacks — post the close to another thread instead).
 *   returns PA_ERR_CLOSE_TIMEOUT when an event / device / hotkey callback did not return within
 *                                3 s. The native object is deliberately leaked (never freed) and
 *                                pa_last_error explains it: the ctx MUST stay valid forever.
 *   Audio callbacks (pa_audio_cb, pa_pull_cb) have no timeout: once Core Audio has stopped the
 *   device, close waits for the running callback without limit.
 *
 *   **CALLBACKS MUST NEVER BLOCK ON, OR SYNCHRONOUSLY MARSHAL TO (Dispatcher.Invoke, Wait(), …),
 *   A THREAD THAT MAY CALL A CLOSE FUNCTION.**
 *   **NEVER CALL A CLOSE FUNCTION WHILE HOLDING A LOCK THAT A CALLBACK NEEDS.**
 *   Breaking either rule deadlocks forever on the audio paths and leaks (PA_ERR_CLOSE_TIMEOUT) on
 *   the event paths. Marshal asynchronously (Dispatcher.Post / BeginInvoke, a channel, a queue).
 *
 * Threads
 * - pa_audio_cb / pa_pull_cb: Core Audio real-time IO thread. Do not block, lock for long or
 *   allocate heavily; copy the samples out (the buffer is only valid during the call).
 * - pa_event_cb: a private serial dispatch queue per handle that only runs client callbacks
 *   (never the IO thread).
 * - pa_notify_cb (device changes): a private serial dispatch queue.
 * - pa_permission_cb: an arbitrary background thread.
 * - pa_hotkey_cb: the main thread (needs a running main event loop; Avalonia provides one).
 *
 * Host application requirements (Info.plist of the .app embedding the library)
 * - NSMicrophoneUsageDescription: required before pa_mic_open / pa_mic_request_permission.
 * - NSAudioCaptureUsageDescription: required before pa_tap_open_bundle_prefix (process tap).
 *   macOS shows its prompt when the tap starts; without the key the app may be terminated by TCC.
 */
#ifndef POLYGLOTTE_AUDIO_H
#define POLYGLOTTE_AUDIO_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

/* ----------------------------------------------------------------------------------------------
 * Constants
 * -------------------------------------------------------------------------------------------- */

/* Error codes (int32_t* err of the open functions, and some return values). */
#define PA_OK 0
#define PA_ERR_INVALID_ARG (-1)       /* NULL callback, empty prefix, bad format, unknown handle… */
#define PA_ERR_DEVICE_NOT_FOUND (-2)  /* no device with that UID, or no channel in that direction */
#define PA_ERR_AUDIO_UNIT (-3)        /* a Core Audio call failed (details in pa_last_error) */
#define PA_ERR_UNSUPPORTED_FORMAT (-4)
#define PA_ERR_PERMISSION_DENIED (-5) /* microphone access denied in System Settings */
#define PA_ERR_INTERNAL (-6)
#define PA_ERR_CLOSE_TIMEOUT (-7)     /* close-like call: a callback is stuck; object leaked, keep ctx */

/* Extra result of the close-like functions (see "Close contract"). */
#define PA_CLOSE_DEFERRED 1

/* Status of pa_tap_open_bundle_prefix. */
#define PA_TAP_OK 0                 /* handle returned, tap running on >= 1 matching process */
#define PA_TAP_NO_PROCESS 1         /* handle returned, no matching process yet: it attaches by itself
                                       when one appears (PA_EVENT_TAP_ATTACHED) */
#define PA_TAP_PERMISSION_DENIED 2  /* NULL handle: audio capture denied in System Settings */
#define PA_TAP_UNSUPPORTED_OS 3     /* NULL handle: macOS older than 14.2 */
#define PA_TAP_ERROR 4              /* NULL handle: bad arguments or Core Audio failure */

/* Options of pa_tap_open_bundle_prefix_ex (bit flags; any other bit is rejected). */
#define PA_TAP_OPTION_MUTE 0x1u     /* mute the tapped processes while the tap exists (CATapDescription
                                       muteBehavior = muted): the user no longer hears them, the tap still
                                       captures them. The host app may replay the captured audio itself.
                                       Without it the tap is not muted (as pa_tap_open_bundle_prefix). */

/* Events (pa_event_cb). The message is UTF-8 English, valid only during the call. */
#define PA_EVENT_DEVICE_LOST 1      /* mic/out: device unplugged or disabled, or (mic) its sample rate
                                       changed. The handle is now silent: close it and reopen. */
#define PA_EVENT_TAP_ATTACHED 2     /* tap: (re)built on the current set of matching processes */
#define PA_EVENT_TAP_DETACHED 3     /* tap: no matching process any more; waiting for one */
#define PA_EVENT_ERROR 4            /* tap: rebuilding failed; retried when the process set changes */
#define PA_EVENT_PERMISSION_DENIED 5 /* tap: audio capture is (now) denied — e.g. the user answered
                                       "Don't Allow" to the prompt shown when the tap started. The
                                       tap is detached (a denied tap only yields silence) and
                                       re-attaches by itself if the permission is granted later. */

/* Permission states. */
#define PA_PERMISSION_UNKNOWN 0     /* not determined yet (macOS will prompt) or cannot be read */
#define PA_PERMISSION_DENIED 1      /* denied or restricted */
#define PA_PERMISSION_AUTHORIZED 2

/* Carbon modifier masks for pa_hotkey_register (Carbon/HIToolbox Events.h). */
#define PA_MOD_CMD 0x0100u
#define PA_MOD_SHIFT 0x0200u
#define PA_MOD_OPTION 0x0800u
#define PA_MOD_CONTROL 0x1000u

/* ----------------------------------------------------------------------------------------------
 * Types
 * -------------------------------------------------------------------------------------------- */

typedef struct pa_handle_s *pa_handle;

/* Captured audio: `frames` frames of `channels` interleaved float32 samples at `sample_rate`. */
typedef void (*pa_audio_cb)(void *ctx, const float *samples, int32_t frames, int32_t channels, double sample_rate);

/* Render pull: fill `buffer` with `frames` frames of `channels` interleaved float32 samples (the
   format given to pa_out_open). The buffer is zeroed before the call: leaving it means silence. */
typedef void (*pa_pull_cb)(void *ctx, float *buffer, int32_t frames, int32_t channels);

/* Asynchronous event (PA_EVENT_*). */
typedef void (*pa_event_cb)(void *ctx, int32_t event, const char *message);

typedef void (*pa_notify_cb)(void *ctx);

/* `status` is a PA_PERMISSION_* value. */
typedef void (*pa_permission_cb)(void *ctx, int32_t status);

/* `id` is the value returned by pa_hotkey_register. */
typedef void (*pa_hotkey_cb)(void *ctx, int32_t id);

/* ----------------------------------------------------------------------------------------------
 * General
 * -------------------------------------------------------------------------------------------- */

/* 4 for this header. Check it right after loading the library. */
int32_t pa_abi_version(void);

/* Frees a string (or any pointer) returned by this library. NULL is accepted. */
void pa_free(void *pointer);

/* Last error message of the calling thread (set by failing calls), or NULL. Free with pa_free. */
char *pa_last_error(void);

/* ----------------------------------------------------------------------------------------------
 * Devices
 * -------------------------------------------------------------------------------------------- */

/* JSON array of the audio devices (private aggregate devices of this library excluded):
     [{"uid": string, "name": string, "isInput": bool, "isOutput": bool, "sampleRate": number,
       "channels": int, "inputChannels": int, "outputChannels": int,
       "isDefaultInput": bool, "isDefaultOutput": bool,
       "transportType": "builtin"|"usb"|"bluetooth"|"virtual"|"aggregate"|"unknown",
       "subDeviceUids": [string]}, ...]
   "channels" is max(inputChannels, outputChannels). "subDeviceUids" lists the sub-devices of an aggregate or
   multi-output device (active ones first, then absent ones of its full list), empty otherwise. A multi-output
   device containing a virtual cable (e.g. BlackHole) sends everything to that cable too: clients must treat it
   as the cable. Never NULL except on allocation failure
   ("[]" when Core Audio fails). Free with pa_free. Any thread. */
char *pa_devices_json(void);

/* Calls `cb` when the device list or the default input/output device changes (coalesced over
   ~150 ms). One registration at a time: a new call replaces the previous one; NULL unregisters.
   Returns PA_OK when the previous callback is no longer running and never will again, or
   PA_CLOSE_DEFERRED / PA_ERR_CLOSE_TIMEOUT for the previous registration (see "Close contract"). */
int32_t pa_set_devices_changed_callback(pa_notify_cb cb, void *ctx);

/* ----------------------------------------------------------------------------------------------
 * Microphone (AUHAL on an explicit device)
 * -------------------------------------------------------------------------------------------- */

/* Microphone permission (PA_PERMISSION_*). Never prompts. */
int32_t pa_mic_permission_status(void);

/* Shows the macOS microphone prompt if the status is not determined; `cb` gets the result
   (immediately when already decided). Needs NSMicrophoneUsageDescription. */
void pa_mic_request_permission(pa_permission_cb cb, void *ctx);

/* Opens and starts capture on the input device `uid` (NULL or "" = system default input).
   Audio arrives on `cb` at the device's own sample rate and channel count (no conversion: resample
   and downmix on the caller side; see pa_mic_format). `event_cb` (may be NULL) receives
   PA_EVENT_DEVICE_LOST. Returns NULL on failure with *err (may be NULL) set to PA_ERR_*. */
pa_handle pa_mic_open(const char *uid, pa_audio_cb cb, pa_event_cb event_cb, void *ctx, int32_t *err);

/* Format delivered by an open microphone. Returns PA_OK, or PA_ERR_INVALID_ARG (outputs zeroed). */
int32_t pa_mic_format(pa_handle mic, double *sample_rate, int32_t *channels);

/* Stops and releases the capture. Idempotent. Returns PA_OK, PA_CLOSE_DEFERRED or
   PA_ERR_CLOSE_TIMEOUT (see "Close contract"). */
int32_t pa_mic_close(pa_handle mic);

/* ----------------------------------------------------------------------------------------------
 * Output (AUHAL bound to an explicit device)
 * -------------------------------------------------------------------------------------------- */

/* Opens and starts output on device `uid` (NULL or "" = system default output). The client format
   is float32 interleaved at `sample_rate` (8000…384000) with `channels` (1…32); Core Audio converts
   to the device format, sample rate included. Mono is sent to every device channel; stereo to the
   first two. `pull_cb` is called on the IO thread for every buffer. `event_cb` (may be NULL)
   receives PA_EVENT_DEVICE_LOST. Returns NULL on failure with *err set to PA_ERR_*. */
pa_handle pa_out_open(const char *uid, double sample_rate, int32_t channels, pa_pull_cb pull_cb,
                      pa_event_cb event_cb, void *ctx, int32_t *err);

/* Stops and releases the output. Idempotent. Returns PA_OK, PA_CLOSE_DEFERRED or
   PA_ERR_CLOSE_TIMEOUT (see "Close contract"). */
int32_t pa_out_close(pa_handle out);

/* ----------------------------------------------------------------------------------------------
 * Application audio capture (Core Audio process tap, macOS 14.2+)
 * -------------------------------------------------------------------------------------------- */

/* "Screen & System Audio Recording → audio only" permission (PA_PERMISSION_*). Never prompts.
   Read through the private TCCAccessPreflight; PA_PERMISSION_UNKNOWN when unavailable. */
int32_t pa_tap_permission_status(void);

/* Captures every process whose bundle identifier starts with `prefix` (case-insensitive), e.g.
   "com.hnc.Discord" for Discord and its helpers (also PTB / Canary). Processes without a bundle
   ID match through their enclosing .app or their parent process. One stereo mixdown tap
   (private, not muted: the user keeps hearing the app) + a private aggregate device + an IOProc.
   The tap is rebuilt when the set of matching audio processes changes (process list listener and
   a 3 s poll); PA_EVENT_TAP_ATTACHED / PA_EVENT_TAP_DETACHED / PA_EVENT_ERROR report it.
   Permission: when it is not known to be granted at open (PA_PERMISSION_UNKNOWN: macOS prompts
   when the tap starts), the 3 s poll re-reads it; if it becomes denied the tap is detached and
   PA_EVENT_PERMISSION_DENIED is posted (a denied tap would otherwise run and deliver silence).
   A creation failure caused by the permission is reported as PA_TAP_PERMISSION_DENIED.
   Audio arrives on `cb` (IO thread) as float32 interleaved, normally 2 channels at the tap rate.
   Returns a handle with *status PA_TAP_OK or PA_TAP_NO_PROCESS, NULL otherwise (*status says why).
   The app needs NSAudioCaptureUsageDescription; macOS prompts when the tap first starts. */
pa_handle pa_tap_open_bundle_prefix(const char *prefix, pa_audio_cb cb, pa_event_cb event_cb, void *ctx,
                                    int32_t *status);

/* Same as pa_tap_open_bundle_prefix with `options` (PA_TAP_OPTION_* flags, 0 = none). With
   PA_TAP_OPTION_MUTE every rebuilt tap mutes the matching processes too; closing the handle (or the
   process exiting: the tap is private) unmutes them. To change the options, close and reopen.
   Unknown option bits: NULL, *status PA_TAP_ERROR, pa_last_error explains. */
pa_handle pa_tap_open_bundle_prefix_ex(const char *prefix, uint32_t options, pa_audio_cb cb, pa_event_cb event_cb,
                                       void *ctx, int32_t *status);

/* 1 when the tap currently captures at least one process, 0 when waiting, PA_ERR_INVALID_ARG for
   an unknown handle. */
int32_t pa_tap_is_attached(pa_handle tap);

/* Destroys the IOProc, the aggregate device and the tap. Idempotent. Returns PA_OK,
   PA_CLOSE_DEFERRED or PA_ERR_CLOSE_TIMEOUT (see "Close contract"). */
int32_t pa_tap_close(pa_handle tap);

/* Diagnostics, creates nothing: JSON object
     {"prefix": string, "permission": "authorized"|"denied"|"unknown", "matchedObjectIDs": [int],
      "processes": [{"matched": bool, "reason": "bundleID"|"enclosingApp"|"ancestor" (if matched),
                     "process": {"objectID", "pid", "bundleID", "executablePath",
                                 "enclosingBundleIDs", "ancestorBundleIDs", "isRunningOutput"}}]}
   Free with pa_free. */
char *pa_tap_dry_run_json(const char *prefix);

/* ----------------------------------------------------------------------------------------------
 * Keychain (generic password in the login keychain, kSecAttrAccessibleAfterFirstUnlock)
 * -------------------------------------------------------------------------------------------- */

/* Creates or replaces the item. Returns 0, PA_ERR_INVALID_ARG, or an OSStatus (Security.framework). */
int32_t pa_keychain_save(const char *service, const char *account, const char *value);

/* Returns the value (free with pa_free) or NULL. *status (may be NULL): 0 found, -25300
   (errSecItemNotFound) absent, PA_ERR_INVALID_ARG, or another OSStatus (e.g. user denied access). */
char *pa_keychain_load(const char *service, const char *account, int32_t *status);

/* Deletes the item. Returns 0 (also when it did not exist), PA_ERR_INVALID_ARG or an OSStatus. */
int32_t pa_keychain_delete(const char *service, const char *account);

/* ----------------------------------------------------------------------------------------------
 * Global hotkeys (Carbon RegisterEventHotKey: no Accessibility permission needed)
 * -------------------------------------------------------------------------------------------- */

/* Registers `key_code` (virtual key code, kVK_* in HIToolbox Events.h, e.g. M = 0x2E, D = 0x02)
   with Carbon `modifiers` (PA_MOD_*; Ctrl+Option = 0x1800). `cb` runs on the main thread.
   Call from the main thread (otherwise the call is synchronously dispatched to it).
   Returns an id > 0, or a negative PA_ERR_* / OSStatus (-9878 eventHotKeyExistsErr: taken). */
int32_t pa_hotkey_register(uint32_t key_code, uint32_t modifiers, pa_hotkey_cb cb, void *ctx);

/* Unregisters; any thread. Unknown ids are ignored (PA_OK). Returns PA_OK, PA_CLOSE_DEFERRED or
   PA_ERR_CLOSE_TIMEOUT (see "Close contract"). */
int32_t pa_hotkey_unregister(int32_t id);

#ifdef __cplusplus
}
#endif

#endif /* POLYGLOTTE_AUDIO_H */
