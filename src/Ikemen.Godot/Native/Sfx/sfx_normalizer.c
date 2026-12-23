/* Ikemen GO v1.0.0 src/sound.go, Normalizer.Stream and NormalizerLR.process. */
#include "sfx_normalizer.h"

#include <math.h>

void sfx_normalizer_init(SfxNormalizer *normalizer) {
    const SfxChannel channel = {.edge = 1, .gain = 1, .average = 1.0 / 32};
    *normalizer = (SfxNormalizer){channel, channel, 4};
}

static double normalize_channel(SfxChannel *channel, double multiplier, double *sample, double rate) {
    channel->bias += (*sample - channel->bias) / (rate / 110.0 + 1);
    channel->fast_bias += (*sample - channel->fast_bias) / (rate / 112640.0 + 1);
    double value = (channel->fast_bias - channel->bias) * multiplier;
    double magnitude = fabs(value);
    if (magnitude > 1) {
        multiplier *= pow(magnitude, -channel->edge);
        channel->edge_delta += 32 * (1 - channel->edge) / (rate + 32);
        value = copysign(1, value);
        magnitude = 1;
    } else {
        const double correction = (1 - pow(1 - magnitude, 64)) * pow(.5 - magnitude, 3);
        multiplier += multiplier * (channel->edge * (1.0 / 32 - channel->average) / channel->gain
            + correction * channel->gain * (1 - channel->edge) / 32) / (rate * 2 / 8.0 + 1);
        channel->edge_delta -= (.5 - channel->average) * channel->edge / (rate * 2);
    }
    channel->gain += (1 - channel->gain * (magnitude + 1.0 / 32)) / (rate * 2);
    channel->average += (magnitude - channel->average) / (rate * 2);
    /* Go rounds to float32 before clamping the edge accumulator. */
    const float edge = (float)(channel->edge + channel->edge_delta);
    channel->edge = edge < 0 ? 0 : edge > 1 ? 1 : edge;
    *sample = value;
    return multiplier;
}

void sfx_normalizer_process(SfxNormalizer *normalizer, SfxSettings settings,
    const SfxFrame *source, SfxFrame *destination, size_t frames) {
    double rate = settings.mix_rate;
    for (size_t i = 0; i < frames; ++i) {
        double left = source ? source[i].left : 0;
        double right = source ? source[i].right : 0;
        double gain = settings.enabled ? normalizer->adaptive_gain : settings.wav_gain;
        double left_gain = normalize_channel(&normalizer->left, gain, &left, rate);
        double right_gain = normalize_channel(&normalizer->right, gain, &right, rate);
        if (settings.enabled) {
            left *= settings.wav_gain;
            right *= settings.wav_gain;
            normalizer->adaptive_gain = fmin(16, fmin(left_gain, right_gain));
        }
        destination[i] = (SfxFrame){(float)left, (float)right};
    }
}
