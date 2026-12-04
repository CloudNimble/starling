/* SPDX-License-Identifier: Apache-2.0 */
#include <arpa/inet.h>
#include <dlfcn.h>
#include <pthread.h>
#include <stdatomic.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/socket.h>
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
    int32_t (*press_key_with_modifiers)(starling_session *, const char *, uint32_t);
    int32_t (*pointer_down)(starling_session *, double, double, int32_t, uint32_t);
    int32_t (*pointer_up)(starling_session *, double, double, int32_t, uint32_t);
    int32_t (*back)(starling_session *);
    int32_t (*forward)(starling_session *);
    int32_t (*reload)(starling_session *);
    void (*stop)(starling_session *);
    int32_t (*can_go_back)(starling_session *);
    int32_t (*can_go_forward)(starling_session *);
    int32_t (*url)(starling_session *, char *, size_t, size_t *);
    int32_t (*title)(starling_session *, char *, size_t, size_t *);
    const char *(*last_error)(void);
    int32_t (*set_device_scale)(starling_session *, double);
    int32_t (*frame_size)(starling_session *, int32_t *, int32_t *);
    int32_t (*needs_render)(starling_session *);
} api;

static starling_session *s;
static uint8_t *first, *before, *after;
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

/* Sizes the buffer with a zero-capacity call, reads the text, and checks that it ends with `suffix`. */
static void expect_text(const char *step, int32_t (*read)(starling_session *, char *, size_t, size_t *),
                        const char *suffix) {
    size_t length = 0;
    if (read(s, NULL, 0, &length) != -1) {
        printf("%-12s zero-capacity call did not fail\n", step);
        failures++;
    }
    char *text = malloc(length + 1);
    check(read(s, text, length + 1, &length), step);
    size_t n = strlen(suffix);
    int ok = strlen(text) == length && length >= n && strcmp(text + length - n, suffix) == 0;
    printf("%-12s \"%s\"%s\n", step, text, ok ? "" : " WRONG");
    failures += !ok;
    free(text);
}

static void expect_flag(const char *step, int32_t value, int32_t expected) {
    printf("%-12s %d%s\n", step, value, value == expected ? "" : " WRONG");
    failures += value != expected;
}

/* Checks the dirty flag, device scale and frame size on the current page, which must be 640x480 and freshly rendered. */
static void expect_frame_pipeline(void) {
    expect_flag("needs_render", api.needs_render(s), 0);
    usleep(50 * 1000);
    check(api.advance(s), "advance");
    expect_flag("idle advance", api.needs_render(s), 0);
    check(api.scroll(s, 400, 300, 0, 50), "scroll");
    expect_flag("scrolled", api.needs_render(s), 1);
    int32_t short_w = 0, short_h = 0;
    int32_t status = api.render(s, after, 16, &short_w, &short_h);
    int ok = status == -1 && short_w == 640 && short_h == 480;
    printf("%-12s returned %d with %dx%d%s\n", "short render", status, short_w, short_h, ok ? "" : " WRONG");
    failures += !ok;
    expect_flag("still dirty", api.needs_render(s), 1);
    render_into(before);
    expect_flag("rendered", api.needs_render(s), 0);

    expect_flag("scale 0", api.set_device_scale(s, 0), -1);
    check(api.set_device_scale(s, 2), "set_device_scale");
    expect_flag("scale dirty", api.needs_render(s), 1);
    int32_t fw = 0, fh = 0;
    check(api.frame_size(s, &fw, &fh), "frame_size");
    ok = fw == 1280 && fh == 960;
    printf("%-12s %dx%d%s\n", "frame_size", fw, fh, ok ? "" : " WRONG");
    failures += !ok;

    size_t capacity = (size_t)fw * fh * 4;
    uint8_t *scaled = malloc(capacity);
    int32_t sw = 0, sh = 0;
    check(api.render(s, scaled, capacity, &sw, &sh), "render at scale 2");
    /* Each 1x pixel at a cell centre should match the 2x pixel at twice its position, across the whole frame. */
    int matched = 0, sampled = 0;
    for (int y = 20; y < 480; y += 40) {
        for (int x = 20; x < 640; x += 40) {
            const uint8_t *a = before + ((size_t)y * 640 + x) * 4;
            const uint8_t *b = scaled + ((size_t)(2 * y) * sw + 2 * x) * 4;
            matched += abs(a[0] - b[0]) <= 8 && abs(a[1] - b[1]) <= 8 && abs(a[2] - b[2]) <= 8;
            sampled++;
        }
    }
    ok = sw == 1280 && sh == 960 && matched * 10 >= sampled * 9;
    printf("%-12s frame %dx%d, %d of %d samples match the 1x frame%s\n", "scale 2", sw, sh, matched, sampled,
           ok ? "" : " WRONG");
    failures += !ok;
    w = sw;
    h = sh;
    if (write_frame("native-scale2", scaled)) { exit(1); }
    free(scaled);

    check(api.set_device_scale(s, 1), "set_device_scale");
    check(api.frame_size(s, &fw, &fh), "frame_size");
    expect_flag("scale 1", fw == 640 && fh == 480, 1);
}

static struct {
    char url[64];
    int32_t status;
    char error[256];
    atomic_int done;
} hung;

static void *navigate_hung(void *unused) {
    (void)unused;
    hung.status = api.navigate(s, hung.url);
    if (hung.status != 0) {
        snprintf(hung.error, sizeof hung.error, "%s", api.last_error());
    }
    atomic_store(&hung.done, 1);
    return NULL;
}

/* Navigates to a local socket that accepts connections but never answers, then stops the load from this thread. */
static void expect_stop(void) {
    int listener = socket(AF_INET, SOCK_STREAM, 0);
    struct sockaddr_in addr = { .sin_family = AF_INET, .sin_addr.s_addr = htonl(INADDR_LOOPBACK) };
    socklen_t size = sizeof addr;
    if (listener < 0 || bind(listener, (struct sockaddr *)&addr, size) != 0 || listen(listener, 4) != 0
        || getsockname(listener, (struct sockaddr *)&addr, &size) != 0) {
        perror("listen");
        exit(1);
    }
    snprintf(hung.url, sizeof hung.url, "http://127.0.0.1:%d/", ntohs(addr.sin_port));

    pthread_t thread;
    pthread_create(&thread, NULL, navigate_hung, NULL);
    usleep(500 * 1000);
    int blocked = !atomic_load(&hung.done);
    double stopped = now_ms();
    api.stop(s);
    pthread_join(thread, NULL);
    close(listener);
    int ok = blocked && hung.status == -1;
    printf("%-12s blocked %d, returned %d after %.0f ms (%s)%s\n", "stop", blocked, hung.status,
           now_ms() - stopped, hung.error, ok ? "" : " WRONG");
    failures += !ok;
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
    LOAD(back) LOAD(forward) LOAD(reload) LOAD(stop) LOAD(can_go_back) LOAD(can_go_forward) LOAD(url) LOAD(title)
    LOAD(set_device_scale) LOAD(frame_size) LOAD(needs_render)
    LOAD(press_key_with_modifiers) LOAD(pointer_down) LOAD(pointer_up)

    s = api.create(WIDTH, HEIGHT);
    if (!s) { fprintf(stderr, "create: %s\n", api.last_error()); return 1; }
    first = malloc(CAPACITY);
    before = malloc(CAPACITY);
    after = malloc(CAPACITY);

    char empty[1];
    size_t length = 1;
    int ok = api.url(s, empty, 1, &length) == 0 && length == 0 && empty[0] == 0
             && api.title(s, empty, 1, &length) == 0 && length == 0;
    printf("%-12s url and title empty before load%s\n", "no page", ok ? "" : " WRONG");
    failures += !ok;

    check(api.navigate(s, argv[2]), "navigate");
    render_into(before);
    printf("first frame after %.1f ms\n", now_ms() - start);
    if (write_frame("native", before)) { return 1; }
    memcpy(first, before, CAPACITY);

    expect_text("url", api.url, "/page.html");
    expect_text("title", api.title, "Native host test");
    expect_flag("can_go_back", api.can_go_back(s), 0);
    check(api.click(s, 505, 386), "click link");
    expect_text("url", api.url, "/page2.html");
    expect_text("title", api.title, "Second page");
    expect_flag("can_go_back", api.can_go_back(s), 1);

    check(api.back(s), "back");
    render_into(after);
    int same = memcmp(first, after, CAPACITY) == 0;
    printf("%-12s frame %s the first frame\n", "back", same ? "matches" : "DIFFERS FROM");
    failures += !same;
    expect_flag("can_go_fwd", api.can_go_forward(s), 1);
    check(api.forward(s), "forward");
    expect_text("forward", api.url, "/page2.html");
    check(api.reload(s), "reload");
    expect_text("reload", api.url, "/page2.html");
    check(api.back(s), "back");

    expect_stop();
    expect_text("after stop", api.url, "/page.html");
    render_into(before);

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

    /* The page writes what it saw into the title. Focus is in #field, which follows #toggle in tab order. */
    check(api.press_key_with_modifiers(s, "Tab", STARLING_MODIFIER_SHIFT), "press_key_with_modifiers");
    expect_text("shift+tab", api.title, "Tab shift to toggle");
    expect_flag("bad modifier", api.press_key_with_modifiers(s, "Tab", 16), -1);

    check(api.pointer_down(s, 40, 400, STARLING_BUTTON_PRIMARY, 0), "pointer_down");
    check(api.pointer_move(s, 60, 420), "pointer_move held");
    check(api.pointer_up(s, 70, 425, STARLING_BUTTON_PRIMARY, STARLING_MODIFIER_SHIFT), "pointer_up");
    expect_text("drag", api.title, "Drag held 1, clicks 1, shift");
    expect_flag("bad button", api.pointer_down(s, 40, 400, 3, 0), -1);
    render_into(before);

    check(api.scroll(s, 400, 300, 0, 100), "scroll");
    expect_pixel_change("scroll", 54, 480);

    check(api.resize(s, 640, 480), "resize");
    render_into(after);
    printf("%-12s frame %dx%d %s\n", "resize", w, h, w == 640 && h == 480 ? "" : "WRONG SIZE");
    failures += !(w == 640 && h == 480);
    expect_frame_pipeline();

    api.destroy(s);
    free(first);
    free(before);
    free(after);
    if (failures) {
        fprintf(stderr, "%d check(s) failed\n", failures);
        return 1;
    }
    return 0;
}
