#ifndef IKEMEN_SFX_NORMALIZER_H
#define IKEMEN_SFX_NORMALIZER_H

#include <stdbool.h>
#include <stddef.h>

typedef struct {
    float left;
    float right;
} SfxFrame;

typedef struct {
    double edge;
    double edge_delta;
    double gain;
    double average;
    double bias;
    double fast_bias;
} SfxChannel;

typedef struct {
    SfxChannel left;
    SfxChannel right;
    double adaptive_gain;
} SfxNormalizer;

typedef struct {
    bool enabled;
    double wav_gain;
    int mix_rate;
} SfxSettings;

void sfx_normalizer_init(SfxNormalizer *normalizer);

/* Mix-rate stereo frames. Source may alias destination, or be NULL for silence. */
void sfx_normalizer_process(SfxNormalizer *normalizer, SfxSettings settings,
    const SfxFrame *source, SfxFrame *destination, size_t frames);

#endif
