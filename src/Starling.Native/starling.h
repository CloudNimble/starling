/* SPDX-License-Identifier: Apache-2.0 */
#ifndef STARLING_H
#define STARLING_H

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

/* One live page. Calls block until the engine finishes. Use a session from one thread at a time. */
typedef struct starling_session starling_session;

/* Viewport in CSS pixels. Returns NULL on failure. */
starling_session *starling_session_create(int32_t width, int32_t height);

/* Waits for any active call, then frees the session. NULL is ignored. */
void starling_session_destroy(starling_session *session);

/* Loads an http, https or file URL (UTF-8). Returns 0, or -1 on failure. */
int32_t starling_navigate(starling_session *session, const char *url);

/* Clicks at viewport CSS pixel (x, y). Returns 0, or -1 on failure. */
int32_t starling_click(starling_session *session, double x, double y);

/*
 * Paints the viewport into buffer as top-down, straight-alpha RGBA, width * 4 bytes per row.
 * Always writes width and height. Returns 0, or -1 when capacity is too small or paint fails.
 */
int32_t starling_render(starling_session *session, uint8_t *buffer, size_t capacity,
                        int32_t *width, int32_t *height);

/* UTF-8 text of this thread's last failure, or NULL. Valid until the next failure on this thread. */
const char *starling_last_error(void);

#ifdef __cplusplus
}
#endif

#endif
