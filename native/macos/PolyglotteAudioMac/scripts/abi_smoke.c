// Links libPolyglotteAudioMac.dylib through include/polyglotte_audio.h and calls the harmless entry
// points (no microphone, no tap, no playback, no keychain, no hotkey). Exit code 0 = OK.
#include "polyglotte_audio.h"

#include <stdio.h>
#include <string.h>

static int failures = 0;
#define CHECK(cond)                                                    \
    do {                                                               \
        if (!(cond)) {                                                 \
            fprintf(stderr, "FAIL %s:%d: %s\n", __FILE__, __LINE__, #cond); \
            failures++;                                                \
        }                                                              \
    } while (0)

static void on_audio(void *ctx, const float *samples, int32_t frames, int32_t channels, double rate) {
    (void)ctx; (void)samples; (void)frames; (void)channels; (void)rate;
}
static void on_pull(void *ctx, float *buffer, int32_t frames, int32_t channels) {
    (void)ctx; (void)buffer; (void)frames; (void)channels;
}
static void on_event(void *ctx, int32_t event, const char *message) { (void)ctx; (void)event; (void)message; }
static void on_notify(void *ctx) { (void)ctx; }

int main(void) {
    CHECK(pa_abi_version() == 4);

    char *json = pa_devices_json();
    CHECK(json != NULL && json[0] == '[');
    printf("devices: %zu bytes of JSON\n", json ? strlen(json) : 0);
    pa_free(json);
    pa_free(NULL);

    int32_t err = 12345;
    pa_handle mic = pa_mic_open("no-such-device", on_audio, on_event, NULL, &err);
    CHECK(mic == NULL && err == PA_ERR_DEVICE_NOT_FOUND);
    char *message = pa_last_error();
    CHECK(message != NULL);
    printf("last error: %s\n", message ? message : "(null)");
    pa_free(message);

    err = 12345;
    pa_handle out = pa_out_open("no-such-device", 48000.0, 2, on_pull, NULL, NULL, &err);
    CHECK(out == NULL && err == PA_ERR_DEVICE_NOT_FOUND);
    err = 12345;
    CHECK(pa_out_open(NULL, 0.0, 2, on_pull, NULL, NULL, &err) == NULL && err == PA_ERR_INVALID_ARG);

    int32_t status = 12345;
    CHECK(pa_tap_open_bundle_prefix("", on_audio, NULL, NULL, &status) == NULL && status == PA_TAP_ERROR);
    status = 12345;
    CHECK(pa_tap_open_bundle_prefix_ex("", PA_TAP_OPTION_MUTE, on_audio, NULL, NULL, &status) == NULL && status == PA_TAP_ERROR);
    status = 12345;
    CHECK(pa_tap_open_bundle_prefix_ex("com.hnc.Discord", 0x80u, on_audio, NULL, NULL, &status) == NULL && status == PA_TAP_ERROR);

    pa_handle bogus = (pa_handle)(uintptr_t)0xFEEDu;
    for (int i = 0; i < 2; i++) {
        CHECK(pa_mic_close(NULL) == PA_OK);
        CHECK(pa_mic_close(bogus) == PA_OK);
        CHECK(pa_out_close(bogus) == PA_OK);
        CHECK(pa_tap_close(bogus) == PA_OK);
        CHECK(pa_hotkey_unregister(4242) == PA_OK);
    }
    CHECK(pa_tap_is_attached(bogus) == PA_ERR_INVALID_ARG);
    double rate = 1;
    int32_t channels = 1;
    CHECK(pa_mic_format(bogus, &rate, &channels) == PA_ERR_INVALID_ARG && rate == 0 && channels == 0);

    char *dry = pa_tap_dry_run_json("com.hnc.Discord");
    CHECK(dry != NULL && strstr(dry, "\"prefix\":\"com.hnc.Discord\"") != NULL);
    pa_free(dry);

    int32_t mic_permission = pa_mic_permission_status();
    int32_t tap_permission = pa_tap_permission_status();
    CHECK(mic_permission >= PA_PERMISSION_UNKNOWN && mic_permission <= PA_PERMISSION_AUTHORIZED);
    CHECK(tap_permission >= PA_PERMISSION_UNKNOWN && tap_permission <= PA_PERMISSION_AUTHORIZED);

    CHECK(pa_keychain_save(NULL, "a", "b") == PA_ERR_INVALID_ARG);
    CHECK(pa_hotkey_register(0x2E, PA_MOD_CONTROL | PA_MOD_OPTION, NULL, NULL) == PA_ERR_INVALID_ARG);

    CHECK(pa_set_devices_changed_callback(on_notify, NULL) == PA_OK);
    CHECK(pa_set_devices_changed_callback(NULL, NULL) == PA_OK);

    if (failures == 0) printf("ABI smoke test: OK\n");
    return failures == 0 ? 0 : 1;
}
