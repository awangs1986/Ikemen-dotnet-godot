#ifndef IKEMEN_FLAC_DECODE_H
#define IKEMEN_FLAC_DECODE_H

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

typedef struct { float left, right; } AudioFrame;

typedef struct {
    AudioFrame *frames;
    size_t frame_count;
    /* FLAC STREAMINFO may declare an unknown length even for a complete stream. */
    uint64_t declared_frames;
    uint32_t sample_rate;
    /* True when STREAMINFO and at least one frame decoded, but the file ended mid-stream. */
    bool truncated;
} FlacPcm;

/* On success the caller owns the decoded frames. On failure no data is retained. */
bool ikemen_decode_flac(const uint8_t *data, size_t size, FlacPcm *pcm);

#endif
