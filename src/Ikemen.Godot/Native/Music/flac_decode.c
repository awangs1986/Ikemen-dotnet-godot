/* Decode native FLAC from the same seekable content bytes used by the BGM loader. */
#include "flac_decode.h"

#include <FLAC/stream_decoder.h>
#include <math.h>
#include <stdlib.h>
#include <string.h>

typedef struct {
    const uint8_t *remaining;
    size_t available;
    FlacPcm pcm;
    size_t capacity;
    bool has_stream_info;
    bool hit_eof;
    bool failed;
    bool error_before_eof;
} FlacInput;

static FLAC__StreamDecoderReadStatus read_input(const FLAC__StreamDecoder *decoder,
    FLAC__byte buffer[], size_t *bytes, void *client) {
    (void)decoder;
    FlacInput *input = client;
    if (input->failed || *bytes == 0) return FLAC__STREAM_DECODER_READ_STATUS_ABORT;
    if (*bytes > input->available) *bytes = input->available;
    if (*bytes == 0) {
        input->hit_eof = true;
        return FLAC__STREAM_DECODER_READ_STATUS_END_OF_STREAM;
    }
    memcpy(buffer, input->remaining, *bytes);
    input->remaining += *bytes;
    input->available -= *bytes;
    return FLAC__STREAM_DECODER_READ_STATUS_CONTINUE;
}

static bool reserve_frames(FlacInput *input, size_t frames) {
    /* Match the output size supported by the desktop PCM buffer. */
    const size_t max_frames = INT32_MAX / sizeof(AudioFrame);
    if (frames > max_frames - input->pcm.frame_count) return false;
    const size_t requested = input->pcm.frame_count + frames;
    if (requested <= input->capacity) return true;

    size_t capacity = input->capacity * 2;
    if (capacity < requested) capacity = requested;
    if (capacity > max_frames) capacity = max_frames;
    AudioFrame *data = realloc(input->pcm.frames, capacity * sizeof(AudioFrame));
    if (!data) return false;
    input->pcm.frames = data;
    input->capacity = capacity;
    return true;
}

static FLAC__StreamDecoderWriteStatus write_frames(const FLAC__StreamDecoder *decoder,
    const FLAC__Frame *frame, const FLAC__int32 *const channels[], void *client) {
    (void)decoder;
    FlacInput *input = client;
    const unsigned int count = frame->header.blocksize;
    const unsigned int rate = frame->header.sample_rate;
    const unsigned int bits = frame->header.bits_per_sample;
    if (input->failed || count == 0 || rate == 0 || bits < 4 || bits > 32 || frame->header.channels == 0 ||
        (input->pcm.sample_rate != 0 && input->pcm.sample_rate != rate) || !reserve_frames(input, count))
        return FLAC__STREAM_DECODER_WRITE_STATUS_ABORT;

    /* Ikemen uses the first two channels, and duplicates the first for mono. */
    const FLAC__int32 *left = channels[0];
    const FLAC__int32 *right = channels[frame->header.channels > 1 ? 1 : 0];
    AudioFrame *output = input->pcm.frames + input->pcm.frame_count;
    const float scale = ldexpf(1.0f, 1 - (int)bits);
    for (unsigned int i = 0; i < count; ++i) output[i] = (AudioFrame){left[i] * scale, right[i] * scale};
    input->pcm.frame_count += count;
    input->pcm.sample_rate = rate;
    return FLAC__STREAM_DECODER_WRITE_STATUS_CONTINUE;
}

static void stream_info(const FLAC__StreamDecoder *decoder, const FLAC__StreamMetadata *metadata, void *client) {
    (void)decoder;
    if (metadata->type != FLAC__METADATA_TYPE_STREAMINFO) return;
    FlacInput *input = client;
    input->has_stream_info = true;
    input->pcm.declared_frames = metadata->data.stream_info.total_samples;
}

static void decode_error(const FLAC__StreamDecoder *decoder, FLAC__StreamDecoderErrorStatus error, void *client) {
    (void)decoder;
    (void)error;
    FlacInput *input = client;
    if (input->available > 0) input->error_before_eof = true;
    input->failed = true;
}

bool ikemen_decode_flac(const uint8_t *data, size_t size, FlacPcm *pcm) {
    FLAC__StreamDecoder *decoder = FLAC__stream_decoder_new();
    if (!decoder) return false;
    FlacInput input = {.remaining = data, .available = size};
    /* libFLAC delivers STREAMINFO by default. Keep its original 36-bit count:
       decoding to the end does not make a length-zero FLAC seekable in beep. */
    const FLAC__StreamDecoderInitStatus status = FLAC__stream_decoder_init_stream(decoder, read_input,
        NULL, NULL, NULL, NULL, write_frames, stream_info, decode_error, &input);
    bool decoded = false;
    if (status == FLAC__STREAM_DECODER_INIT_STATUS_OK &&
        FLAC__stream_decoder_process_until_end_of_metadata(decoder) && !input.failed && input.has_stream_info) {
        decoded = true;
        while (FLAC__stream_decoder_get_state(decoder) < FLAC__STREAM_DECODER_END_OF_STREAM) {
            if (!FLAC__stream_decoder_process_single(decoder) || input.failed) {
                decoded = false;
                break;
            }
        }
    }
    const bool complete = decoded && !input.failed && input.has_stream_info && input.pcm.frame_count > 0 &&
        (!input.pcm.declared_frames || input.pcm.declared_frames == input.pcm.frame_count);
    /* Upstream beep/flac opens after STREAMINFO + first frame; a truncated tail fails on seek/EOF. */
    const bool truncated_tail = !complete && input.failed && !input.error_before_eof && input.hit_eof &&
        input.available == 0 && input.has_stream_info && input.pcm.frame_count > 0 &&
        input.pcm.declared_frames > 0 && input.pcm.frame_count < input.pcm.declared_frames;
    const bool success = complete || truncated_tail;
    input.pcm.truncated = truncated_tail;
    FLAC__stream_decoder_delete(decoder);
    if (success) *pcm = input.pcm;
    else free(input.pcm.frames);
    return success;
}
