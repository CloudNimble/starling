/* SPDX-License-Identifier: Apache-2.0 */
#ifndef STARLING_H
#define STARLING_H

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

/*
 * One live page. Calls block until the engine finishes. Use a session from one thread at a time.
 * Every int32_t call returns 0, or -1 on failure with starling_last_error set.
 */
typedef struct starling_session starling_session;

/* Viewport in CSS pixels. Returns NULL on failure. */
starling_session *starling_session_create(int32_t width, int32_t height);

/* Waits for any active call, then frees the session. NULL is ignored. */
void starling_session_destroy(starling_session *session);

/* Loads an http, https or file URL (UTF-8). */
int32_t starling_navigate(starling_session *session, const char *url);

/* Clicks at viewport CSS pixel (x, y). */
int32_t starling_click(starling_session *session, double x, double y);

/* Runs due timers, scroll events and animation frames. Page time is wall-clock time since the last navigation. */
int32_t starling_advance(starling_session *session);

/* Changes the viewport to width x height CSS pixels. */
int32_t starling_resize(starling_session *session, int32_t width, int32_t height);

/* Scrolls the scroll container under viewport point (x, y), or the page when none can scroll, by a CSS-pixel delta. */
int32_t starling_scroll(starling_session *session, double x, double y, double delta_x, double delta_y);

/* Moves the pointer to viewport point (x, y), dispatching mouseover, mouseout and mousemove. */
int32_t starling_pointer_move(starling_session *session, double x, double y);

/* Inserts UTF-8 text into the focused text control. Fails when no text control has focus. */
int32_t starling_type_text(starling_session *session, const char *text);

/* Presses a DOM key name such as "Enter" or "Backspace" (UTF-8) on the focused element, or the document. No modifiers. */
int32_t starling_press_key(starling_session *session, const char *key);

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
