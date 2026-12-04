/* SPDX-License-Identifier: Apache-2.0 */
#include <dlfcn.h>
#include <stdio.h>
#include <stdlib.h>
#include <time.h>

#include "../../src/Starling.Native/starling.h"

#define WIDTH 800
#define HEIGHT 600

typedef starling_session *(*create_fn)(int32_t, int32_t);
typedef void (*destroy_fn)(starling_session *);
typedef int32_t (*navigate_fn)(starling_session *, const char *);
typedef int32_t (*click_fn)(starling_session *, double, double);
typedef int32_t (*render_fn)(starling_session *, uint8_t *, size_t, int32_t *, int32_t *);
typedef const char *(*error_fn)(void);

static double now_ms(void) {
    struct timespec ts;
    clock_gettime(CLOCK_MONOTONIC, &ts);
    return ts.tv_sec * 1000.0 + ts.tv_nsec / 1e6;
}

static int write_frame(const char *stem, const uint8_t *rgba, int32_t w, int32_t h) {
    char path[512];
    snprintf(path, sizeof path, "%s.rgba", stem);
    FILE *raw = fopen(path, "wb");
    if (!raw) { perror(path); return 1; }
    fwrite(rgba, 4, (size_t)w * h, raw);
    fclose(raw);

    snprintf(path, sizeof path, "%s.ppm", stem);
    FILE *ppm = fopen(path, "wb");
    if (!ppm) { perror(path); return 1; }
    fprintf(ppm, "P6\n%d %d\n255\n", w, h);
    for (size_t i = 0; i < (size_t)w * h; i++) {
        fwrite(rgba + i * 4, 1, 3, ppm);
    }
    fclose(ppm);
    printf("wrote %s (%dx%d)\n", path, w, h);
    return 0;
}

int main(int argc, char **argv) {
    if (argc != 4) {
        fprintf(stderr, "usage: %s <libStarling.Native.dylib> <url> <out-dir>\n", argv[0]);
        return 2;
    }
    double start = now_ms();

    void *lib = dlopen(argv[1], RTLD_NOW);
    if (!lib) { fprintf(stderr, "dlopen: %s\n", dlerror()); return 1; }
    create_fn create = (create_fn)dlsym(lib, "starling_session_create");
    destroy_fn destroy = (destroy_fn)dlsym(lib, "starling_session_destroy");
    navigate_fn navigate = (navigate_fn)dlsym(lib, "starling_navigate");
    click_fn click = (click_fn)dlsym(lib, "starling_click");
    render_fn render = (render_fn)dlsym(lib, "starling_render");
    error_fn last_error = (error_fn)dlsym(lib, "starling_last_error");
    if (!create || !destroy || !navigate || !click || !render || !last_error) {
        fprintf(stderr, "missing export\n");
        return 1;
    }

    starling_session *s = create(WIDTH, HEIGHT);
    if (!s) { fprintf(stderr, "create: %s\n", last_error()); return 1; }

    size_t capacity = (size_t)WIDTH * HEIGHT * 4;
    uint8_t *before = malloc(capacity);
    uint8_t *after = malloc(capacity);
    int32_t w = 0, h = 0;
    char stem[512];

    if (navigate(s, argv[2]) != 0) { fprintf(stderr, "navigate: %s\n", last_error()); return 1; }
    if (render(s, before, capacity, &w, &h) != 0) { fprintf(stderr, "render: %s\n", last_error()); return 1; }
    printf("first frame after %.1f ms\n", now_ms() - start);
    snprintf(stem, sizeof stem, "%s/native", argv[3]);
    if (write_frame(stem, before, w, h)) { return 1; }

    /* Click the page's Toggle button; its handler changes the button colour. */
    const double x = 40, y = 290;
    if (click(s, x, y) != 0) { fprintf(stderr, "click: %s\n", last_error()); return 1; }
    if (render(s, after, capacity, &w, &h) != 0) { fprintf(stderr, "render: %s\n", last_error()); return 1; }
    snprintf(stem, sizeof stem, "%s/native-clicked", argv[3]);
    if (write_frame(stem, after, w, h)) { return 1; }
    size_t i = ((size_t)y * w + (size_t)x) * 4;
    printf("pixel at (%.0f,%.0f): before #%02x%02x%02x, after #%02x%02x%02x\n", x, y,
           before[i], before[i + 1], before[i + 2], after[i], after[i + 1], after[i + 2]);

    destroy(s);
    free(before);
    free(after);
    return 0;
}
