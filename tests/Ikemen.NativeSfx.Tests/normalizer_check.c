#include "sfx_normalizer.h"

#include <math.h>
#include <stdio.h>
#include <stdlib.h>

/* Independent values from the fixed Go NormalizerLR on the same float32 stereo source. */
typedef struct {
    int frame;
    SfxFrame expected;
} Checkpoint;

static const Checkpoint go_oracle[] = {
    { 0, {-.524181604f, -.480499804f} },
    { 511, {-.335422605f, .190733939f} },
    { 512, {-.5f, .5f} },
    { 1000, {-.191876635f, .406718343f} },
    { 4096, {-.142323688f, -.178067207f} },
    { 8192, {-.057545628f, -.330345601f} },
    { 11999, {.324623823f, -.602484882f} },
    { 12000, {.489999622f, -.835219920f} },
    { 12999, {-.945317507f, -.848359466f} },
};

/* The same kernel from dbdbd6e at 44.1 kHz, with toggles inside an interval of dry zeros. */
static const Checkpoint silence_oracle[] = {
    { 1023, {.043178517f, -.15292309f} },
    { 1024, {.018004622f, -.040919375f} },
    { 1025, {.010907185f, -.009411522f} },
    { 1599, {.0019467764f, .00070035f} },
    { 1600, {.0015983703f, .00057501136f} },
    { 2999, {4.8985064e-5f, 1.7622306e-5f} },
    { 3000, {.0001102513f, 3.9662744e-5f} },
    { 4095, {7.2056905e-6f, 2.5922366e-6f} },
    { 4096, {-.2625731f, -.32317314f} },
    { 4097, {-.3256995f, -.39983132f} },
    { 5119, {.3734878f, -.11118839f} },
};

static bool matches(int frame, SfxFrame actual, SfxFrame expected) {
    if (fabsf(actual.left - expected.left) <= 1e-7f && fabsf(actual.right - expected.right) <= 1e-7f) return true;
    fprintf(stderr, "Frame %d: expected %.9f %.9f, got %.9f %.9f\n",
        frame, expected.left, expected.right, actual.left, actual.right);
    return false;
}

static SfxFrame signal_at(int frame) {
    return (SfxFrame){(frame % 97 - 48) / 32.f, (frame % 67 - 33) / 24.f};
}

int main(void) {
    SfxNormalizer normalizer;
    sfx_normalizer_init(&normalizer);
    size_t next = 0;
    for (int i = 0; i < 13000; ++i) {
        SfxFrame frame = signal_at(i);
        SfxSettings settings = {i >= 512 && i < 12000, i < 4096 ? .5 : i < 8192 ? .25 : .75, 48000};
        sfx_normalizer_process(&normalizer, settings, &frame, &frame, 1);
        if (next < sizeof(go_oracle) / sizeof(go_oracle[0]) && i == go_oracle[next].frame) {
            if (!matches(i, frame, go_oracle[next++].expected)) return EXIT_FAILURE;
        }
    }
    puts("PASS 13,000-frame Go normalizer fixture tracks off, clipping, gain changes and state across toggles");

    sfx_normalizer_init(&normalizer);
    next = 0;
    for (int i = 0; i < 5120; ++i) {
        bool enabled = (i >= 512 && i < 1600) || i >= 3000;
        SfxSettings settings = {enabled, i < 1600 ? .35 : i < 3000 ? .2 : .65, 44100};
        bool silent = i >= 1024 && i < 4096;
        SfxFrame frame = signal_at(i);
        sfx_normalizer_process(&normalizer, settings, silent ? NULL : &frame, &frame, 1);
        if (next < sizeof(silence_oracle) / sizeof(silence_oracle[0]) && i == silence_oracle[next].frame) {
            if (!matches(i, frame, silence_oracle[next++].expected)) return EXIT_FAILURE;
        }
    }
    puts("PASS 5,120-frame C# normalizer fixture preserves state through silence, two toggles and resumed sound");
    return EXIT_SUCCESS;
}
