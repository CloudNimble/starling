/* SPDX-License-Identifier: Apache-2.0 */
#include <dlfcn.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include <unistd.h>

#include "../../src/Starling.Native/starling.h"

#define WIDTH 800
#define HEIGHT 600
#define CAPACITY ((size_t)WIDTH * HEIGHT * 4)

static struct {
    starling_session *(*create)(int32_t, int32_t);
    void (*destroy)(starling_session *);
    int32_t (*navigate)(starling_session *, const char *);
    int32_t (*click)(starling_session *, double, double);
    int32_t (*render)(starling_session *, uint8_t *, size_t, int32_t *, int32_t *);
    int32_t (*advance)(starling_session *);
    int32_t (*resize)(starling_session *, int32_t, int32_t);
    int32_t (*scroll)(starling_session *, double, double, double, double);
    int32_t (*pointer_move)(starling_session *, double, double);
    int32_t (*type_text)(starling_session *, const char *);
    int32_t (*press_key)(starling_session *, const char *);
    const char *(*last_error)(void);
} api;

static starling_session *s;
static uint8_t *before, *after;
static int32_t w, h;
static const char *out_dir;
static int failures;

static double now_ms(void) {
    struct timespec ts;
    clock_gettime(CLOCK_MONOTONIC, &ts);
    return ts.tv_sec * 1000.0 + ts.tv_nsec / 1e6;
}

static void check(int32_t status, const char *what) {
    if (status != 0) {
        fprintf(stderr, "%s: %s\n", what, api.last_error());
        exit(1);
    }
}

static void render_into(uint8_t *buffer) {
    check(api.render(s, buffer, CAPACITY, &w, &h), "render");
}

static int write_frame(const char *name, const uint8_t *rgba) {
    char path[512];
    snprintf(path, sizeof path, "%s/%s.rgba", out_dir, name);
    FILE *raw = fopen(path, "wb");
    if (!raw) { perror(path); return 1; }
    fwrite(rgba, 4, (size_t)w * h, raw);
    fclose(raw);

    snprintf(path, sizeof path, "%s/%s.ppm", out_dir, name);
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

/* Renders into `after`, reports the pixel at (x, y) against `before`, then keeps `after` as the new baseline. */
static void expect_pixel_change(const char *step, int x, int y) {
    render_into(after);
    size_t i = ((size_t)y * w + (size_t)x) * 4;
    int changed = memcmp(before + i, after + i, 3) != 0;
    printf("%-12s pixel (%d,%d): #%02x%02x%02x -> #%02x%02x%02x %s\n", step, x, y,
           before[i], before[i + 1], before[i + 2], after[i], after[i + 1], after[i + 2],
           changed ? "changed" : "UNCHANGED");
    failures += !changed;
    memcpy(before, after, CAPACITY);
}

/* Counts pixels that differ between `before` and a fresh render inside a rectangle. */
static void expect_region_change(const char *step, int x0, int y0, int x1, int y1) {
    render_into(after);
    int count = 0;
    for (int y = y0; y < y1; y++) {
        for (int x = x0; x < x1; x++) {
            size_t i = ((size_t)y * w + (size_t)x) * 4;
            count += memcmp(before + i, after + i, 3) != 0;
        }
    }
    printf("%-12s %d pixels changed in (%d,%d)-(%d,%d)%s\n", step, count, x0, y0, x1, y1,
           count ? "" : " UNCHANGED");
    failures += count == 0;
    memcpy(before, after, CAPACITY);
}

#define LOAD(name) \
    if (!(*(void **)&api.name = dlsym(lib, "starling_" #name))) { \
        fprintf(stderr, "missing export starling_%s\n", #name); return 1; }

int main(int argc, char **argv) {
    if (argc != 4) {
        fprintf(stderr, "usage: %s <libStarling.Native.dylib> <url> <out-dir>\n", argv[0]);
        return 2;
    }
    out_dir = argv[3];
    double start = now_ms();

    void *lib = dlopen(argv[1], RTLD_NOW);
    if (!lib) { fprintf(stderr, "dlopen: %s\n", dlerror()); return 1; }
    if (!(*(void **)&api.create = dlsym(lib, "starling_session_create"))) { return 1; }
    if (!(*(void **)&api.destroy = dlsym(lib, "starling_session_destroy"))) { return 1; }
    LOAD(navigate) LOAD(click) LOAD(render) LOAD(advance) LOAD(resize)
    LOAD(scroll) LOAD(pointer_move) LOAD(type_text) LOAD(press_key) LOAD(last_error)

    s = api.create(WIDTH, HEIGHT);
    if (!s) { fprintf(stderr, "create: %s\n", api.last_error()); return 1; }
    before = malloc(CAPACITY);
    after = malloc(CAPACITY);

    check(api.navigate(s, argv[2]), "navigate");
    render_into(before);
    printf("first frame after %.1f ms\n", now_ms() - start);
    if (write_frame("native", before)) { return 1; }

    /* Each step below triggers one page handler or engine behaviour, then checks the frame. */
    check(api.click(s, 40, 290), "click");
    expect_pixel_change("click", 40, 290);

    check(api.pointer_move(s, 54, 408), "pointer_move");
    expect_pixel_change("pointer_move", 54, 408);

    check(api.press_key(s, "Enter"), "press_key");
    expect_pixel_change("press_key", 134, 408);

    check(api.click(s, 364, 399), "click input");
    render_into(before);
    check(api.type_text(s, "Hello"), "type_text");
    expect_region_change("type_text", 264, 378, 470, 420);

    usleep(300 * 1000);
    check(api.advance(s), "advance");
    expect_pixel_change("advance", 214, 408);
    if (write_frame("native-input", before)) { return 1; }

    check(api.scroll(s, 400, 300, 0, 100), "scroll");
    expect_pixel_change("scroll", 54, 480);

    check(api.resize(s, 640, 480), "resize");
    render_into(after);
    printf("%-12s frame %dx%d %s\n", "resize", w, h, w == 640 && h == 480 ? "" : "WRONG SIZE");
    failures += !(w == 640 && h == 480);

    api.destroy(s);
    free(before);
    free(after);
    if (failures) {
        fprintf(stderr, "%d check(s) failed\n", failures);
        return 1;
    }
    return 0;
}
