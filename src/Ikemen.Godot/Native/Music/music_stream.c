/* Resampled playback of file-backed Tracker music and decoded stereo PCM. */
#include "music_stream.h"
#include "flac_decode.h"

#include <stdbool.h>
#include <math.h>
#include <stdint.h>
#include <stdatomic.h>
#include <stdlib.h>
#include <string.h>
#include <xmp.h>

enum { source_rate = 44100, block_frames = 2048 };
/* Godot 4.7.2 AudioStreamPlaybackResampled::mix compares the count returned
   by _mix_resampled against an index including four history frames. Its
   cubic interpolator emits the sample two frames behind that index. */
enum { cubic_history = 4, cubic_delay = 2 };
enum { invalid_input = -100, no_context = -102 };

/* The 64-bit Godot 4.7.2 String and StringName are each one pointer wide. */
typedef struct { uintptr_t storage; } GodotString;
typedef struct { uintptr_t storage[2]; } GodotBytes;

_Static_assert(sizeof(AudioFrame) == 2 * sizeof(float), "Godot uses two adjacent float samples per audio frame.");
_Static_assert(ATOMIC_LLONG_LOCK_FREE == 2, "The resampled mixer must not lock the playback cursor.");

typedef struct {
    int64_t sample_rate;
    int64_t start_frame;
    int64_t loop_start;
    int64_t loop_end;
    int64_t repeats; /* -1 wraps indefinitely, positive values count remaining wraps. */
} PcmSettings;

typedef struct {
    atomic_uint references;
    PcmSettings settings;
    int64_t frame_count;     /* Storage bound, also used for the final sequential pass. */
    int64_t declared_frames; /* Script length and seek bound. Zero means unknown. */
    bool truncated;          /* True for a FLAC stream truncated after its first frame; seek fails with EOF. */
    AudioFrame *frames;
} PcmClip;

typedef struct {
    xmp_context context;
    char *path;
    int64_t tracker_frames;
    PcmSettings tracker_settings;
    PcmClip *clip;
} MusicStream;

typedef struct {
    xmp_context context;
    GDExtensionObjectPtr object;
    atomic_bool playing;
    PcmClip *clip;
    atomic_llong next_frame;
    int64_t start_frame, loop_start, loop_end;
    int64_t remaining_repeats, tracker_frames;
    int drain_frames;
    bool started;
    int16_t samples[block_frames * 2];
} MusicPlayback;

static struct {
    GDExtensionInterfaceStringNameNewWithLatin1Chars string_name_new_with_latin1_chars;
    GDExtensionInterfaceStringNewWithUtf8Chars string_new_with_utf8_chars;
    GDExtensionInterfaceStringToUtf8Chars string_to_utf8_chars;
    GDExtensionInterfaceVariantGetPtrOperatorEvaluator variant_get_ptr_operator_evaluator;
    GDExtensionInterfaceVariantGetPtrDestructor variant_get_ptr_destructor;
    GDExtensionInterfaceVariantGetPtrBuiltinMethod variant_get_ptr_builtin_method;
    GDExtensionInterfacePackedByteArrayOperatorIndexConst packed_byte_array_operator_index_const;
    GDExtensionInterfaceClassdbGetMethodBind classdb_get_method_bind;
    GDExtensionInterfaceClassdbRegisterExtensionClass6 classdb_register_extension_class6;
    GDExtensionInterfaceClassdbUnregisterExtensionClass classdb_unregister_extension_class;
    GDExtensionInterfaceClassdbRegisterExtensionClassMethod classdb_register_extension_class_method;
    GDExtensionInterfaceClassdbConstructObject3 classdb_construct_object3;
    GDExtensionInterfaceObjectSetInstance object_set_instance;
    GDExtensionInterfaceObjectMethodBindPtrcall object_method_bind_ptrcall;
    GDExtensionInterfaceObjectDestroy object_destroy;
    GDExtensionInterfaceRefSetObject ref_set_object;
    GDExtensionInterfaceGetVariantToTypeConstructor get_variant_to_type_constructor;
    GDExtensionInterfaceGetVariantFromTypeConstructor get_variant_from_type_constructor;
    GDExtensionInterfaceVariantGetType variant_get_type;
} godot;

static GDExtensionClassLibraryPtr library;
static GDExtensionPtrDestructor destroy_name, destroy_string, destroy_bytes;
static GDExtensionPtrOperatorEvaluator same_name;
static GDExtensionPtrBuiltInMethod packed_bytes_size;
static GDExtensionTypeFromVariantConstructorFunc read_string, read_bytes, read_integer;
static GDExtensionVariantFromTypeConstructorFunc write_integer;
static GDExtensionMethodBindPtr notification, unreference, begin_resample;

static GodotString stream_name, stream_base, playback_name, playback_base;
typedef struct {
    const char *text;
    uint32_t hash;
    GDExtensionClassCallVirtual callback;
    GodotString name;
} VirtualMethod;

static void dispose_context(xmp_context context) {
    if (!context) return;
    xmp_end_player(context);
    xmp_release_module(context);
    xmp_free_context(context);
}

static int open_context(const char *path, xmp_context *result, int64_t *estimated_frames) {
    xmp_context context = xmp_create_context();
    if (!context) return no_context;
    int status = xmp_load_module(context, path);
    if (status == 0) {
        if (estimated_frames) {
            struct xmp_frame_info info = {0};
            xmp_get_frame_info(context, &info);
            *estimated_frames = (int64_t)info.total_time * source_rate / 1000;
        }
        status = xmp_start_player(context, source_rate, 0);
        if (status == 0) {
            *result = context;
            return 0;
        }
        xmp_release_module(context);
    }
    xmp_free_context(context);
    return status;
}

static void release_pcm(PcmClip *clip) {
    if (clip && atomic_fetch_sub_explicit(&clip->references, 1, memory_order_acq_rel) == 1) {
        free(clip->frames);
        free(clip);
    }
}

static void clear_stream(MusicStream *stream) {
    dispose_context(stream->context);
    free(stream->path);
    release_pcm(stream->clip);
    *stream = (MusicStream){0};
}

static void postinitialize(GDExtensionObjectPtr object) {
    int64_t what = 0; /* Object.NOTIFICATION_POSTINITIALIZE */
    GDExtensionBool reversed = 0;
    const GDExtensionConstTypePtr arguments[] = {&what, &reversed};
    godot.object_method_bind_ptrcall(notification, object, arguments, NULL);
}

static GDExtensionObjectPtr create_stream(void *data, GDExtensionBool notify) {
    (void)data;
    MusicStream *stream = calloc(1, sizeof(*stream));
    if (!stream) return NULL;
    GDExtensionObjectPtr object = godot.classdb_construct_object3(&stream_base);
    if (!object) {
        free(stream);
        return NULL;
    }
    godot.object_set_instance(object, &stream_name, stream);
    if (notify) postinitialize(object);
    return object;
}

static void free_stream(void *data, GDExtensionClassInstancePtr self) {
    (void)data;
    MusicStream *stream = self;
    clear_stream(stream);
    free(stream);
}

static GDExtensionObjectPtr create_playback(void *data, GDExtensionBool notify) {
    MusicStream *stream = data;
    MusicPlayback *playback = calloc(1, sizeof(*playback));
    if (!playback) return NULL;
    atomic_init(&playback->playing, false);
    atomic_init(&playback->next_frame, 0);
    if (stream && stream->path) {
        playback->context = stream->context;
        stream->context = NULL;
        if (!playback->context && open_context(stream->path, &playback->context, NULL) != 0) {
            free(playback);
            return NULL;
        }
        playback->tracker_frames = stream->tracker_frames;
        playback->loop_start = stream->tracker_settings.loop_start;
        playback->loop_end = stream->tracker_settings.loop_end;
        playback->remaining_repeats = stream->tracker_settings.repeats;
    }
    playback->object = godot.classdb_construct_object3(&playback_base);
    if (!playback->object) {
        dispose_context(playback->context);
        free(playback);
        return NULL;
    }
    if (stream && stream->clip) {
        playback->clip = stream->clip;
        atomic_fetch_add_explicit(&playback->clip->references, 1, memory_order_relaxed);
        playback->start_frame = stream->clip->settings.start_frame;
        playback->loop_start = stream->clip->settings.loop_start;
        playback->loop_end = stream->clip->settings.loop_end;
        playback->remaining_repeats = stream->clip->settings.repeats;
    }
    godot.object_set_instance(playback->object, &playback_name, playback);
    if (notify) postinitialize(playback->object);
    return playback->object;
}

static void free_playback(void *data, GDExtensionClassInstancePtr self) {
    (void)data;
    MusicPlayback *playback = self;
    dispose_context(playback->context);
    release_pcm(playback->clip);
    free(playback);
}

static void instantiate(GDExtensionClassInstancePtr self, const GDExtensionConstTypePtr *args, GDExtensionTypePtr out) {
    (void)args;
    GDExtensionObjectPtr object = create_playback(self, 1);
    if (!object) return;
    godot.ref_set_object(out, object);
    GDExtensionBool destroy = 0;
    godot.object_method_bind_ptrcall(unreference, object, NULL, &destroy);
    if (destroy) godot.object_destroy(object);
}

static void start(GDExtensionClassInstancePtr self, const GDExtensionConstTypePtr *args, GDExtensionTypePtr out) {
    (void)out;
    MusicPlayback *playback = self;
    if (playback->clip) {
        const PcmClip *clip = playback->clip;
        const double frames = *(const double *)args[0] * clip->settings.sample_rate;
        int64_t initial = playback->start_frame;
        if (frames > 0) initial = frames < clip->declared_frames ? llround(frames) : clip->declared_frames;
        atomic_store_explicit(&playback->next_frame, initial, memory_order_relaxed);
        playback->drain_frames = 0;
        playback->remaining_repeats = clip->settings.repeats;
    } else {
        if (!playback->context) return;
        /* The original ignores tracker seeks, including the initial BGM position. */
        xmp_restart_module(playback->context);
        xmp_play_buffer(playback->context, NULL, 0, 0);
    }
    playback->started = true;
    atomic_store_explicit(&playback->playing, true, memory_order_relaxed);
    godot.object_method_bind_ptrcall(begin_resample, playback->object, NULL, NULL);
}

static void stop(GDExtensionClassInstancePtr self, const GDExtensionConstTypePtr *args, GDExtensionTypePtr out) {
    (void)args;
    (void)out;
    MusicPlayback *playback = self;
    atomic_store_explicit(&playback->playing, false, memory_order_relaxed);
}

static void is_playing(GDExtensionClassInstancePtr self, const GDExtensionConstTypePtr *args, GDExtensionTypePtr out) {
    (void)args;
    MusicPlayback *playback = self;
    *(GDExtensionBool *)out = atomic_load_explicit(&playback->playing, memory_order_relaxed);
}

static void position(GDExtensionClassInstancePtr self, const GDExtensionConstTypePtr *args, GDExtensionTypePtr out) {
    (void)args;
    MusicPlayback *playback = self;
    *(double *)out = playback->clip ?
        (double)atomic_load_explicit(&playback->next_frame, memory_order_relaxed) / playback->clip->settings.sample_rate : 0;
}

static void sampling_rate(GDExtensionClassInstancePtr self, const GDExtensionConstTypePtr *args, GDExtensionTypePtr out) {
    (void)args;
    MusicPlayback *playback = self;
    *(double *)out = playback->clip ? playback->clip->settings.sample_rate : source_rate;
}

static void duration(GDExtensionClassInstancePtr self, const GDExtensionConstTypePtr *args, GDExtensionTypePtr out) {
    (void)args;
    MusicStream *stream = self;
    *(double *)out = stream->clip ? (double)stream->clip->declared_frames / stream->clip->settings.sample_rate : 0;
}

static int64_t mix_pcm(MusicPlayback *playback, AudioFrame *destination, int64_t frames) {
    const PcmClip *clip = playback->clip;
    int64_t position = atomic_load_explicit(&playback->next_frame, memory_order_relaxed);
    int64_t written = 0;
    while (written < frames && atomic_load_explicit(&playback->playing, memory_order_relaxed)) {
        if (playback->remaining_repeats && position >= playback->loop_end) {
            if (playback->remaining_repeats > 0) --playback->remaining_repeats;
            /* StreamLooper consumes the request before seeking. An unknown
               length or truncated FLAC yields EOF on seek, including the final finite wrap.
               Never spin on an empty interval for an infinite loop. */
            if (!clip->declared_frames || clip->truncated) {
                atomic_store_explicit(&playback->playing, false, memory_order_relaxed);
                break;
            }
            position = playback->loop_start;
        }
        /* The last pass continues through the tail of the decoded track.
           Never read past stored frames when declared_frames exceeds readable audio. */
        int64_t end = playback->remaining_repeats ? playback->loop_end : clip->frame_count;
        if (end > clip->frame_count) end = clip->frame_count;
        const int64_t available = end - position;
        if (available <= 0) {
            atomic_store_explicit(&playback->playing, false, memory_order_relaxed);
            break;
        }
        const int64_t count = available < frames - written ? available : frames - written;
        memcpy(destination + written, clip->frames + position, (size_t)count * sizeof(AudioFrame));
        position += count;
        written += count;
        if (position == clip->frame_count && !playback->remaining_repeats)
            playback->drain_frames = cubic_history + cubic_delay;
    }
    atomic_store_explicit(&playback->next_frame, position, memory_order_relaxed);
    return written;
}

static int64_t mix_tracker(MusicPlayback *playback, AudioFrame *destination, int64_t frames) {
    int64_t written = 0;
    while (written < frames && atomic_load_explicit(&playback->playing, memory_order_relaxed)) {
        const int left = frames - written > block_frames ? block_frames : (int)(frames - written);
        /* The original passes zero here. The module's own order list keeps running independently
           of the BGM loop flags. Only the loader and Godot's stream lifecycle can stop it. */
        if (xmp_play_buffer(playback->context, playback->samples, left * 4, 0) < 0) {
            atomic_store_explicit(&playback->playing, false, memory_order_relaxed);
            break;
        }
        for (int i = 0; i < left; ++i)
            destination[written + i] = (AudioFrame){playback->samples[i * 2] / 32768.0f,
                                                   playback->samples[i * 2 + 1] / 32768.0f};
        written += left;
    }
    return written;
}

static void mix(GDExtensionClassInstancePtr self, const GDExtensionConstTypePtr *args, GDExtensionTypePtr out) {
    MusicPlayback *playback = self;
    AudioFrame *destination;
    memcpy(&destination, args[0], sizeof(destination));
    const int64_t frames = *(const int64_t *)args[1];
    const int64_t written = playback->clip ? mix_pcm(playback, destination, frames) : mix_tracker(playback, destination, frames);
    for (int64_t i = written; i < frames; ++i) destination[i] = (AudioFrame){0, 0};
    /* Keep the interpolator alive until it has emitted the last real frame.
       Count only initialized silence, including a spill into the next block.
       Neither the source cursor nor the loop interval includes this drain. */
    int64_t drain = playback->drain_frames;
    if (drain > frames - written) drain = frames - written;
    playback->drain_frames -= (int)drain;
    *(int64_t *)out = written + drain;
}

static VirtualMethod stream_methods[] = {
    {"_instantiate_playback", UINT32_C(3093715447), instantiate, {0}},
    {"_get_length", UINT32_C(1740695150), duration, {0}},
};

static VirtualMethod playback_methods[] = {
    {"_start", UINT32_C(373806689), start, {0}},
    {"_stop", UINT32_C(3218959716), stop, {0}},
    {"_is_playing", UINT32_C(36873697), is_playing, {0}},
    {"_get_playback_position", UINT32_C(1740695150), position, {0}},
    {"_get_stream_sampling_rate", UINT32_C(1740695150), sampling_rate, {0}},
    {"_mix_resampled", UINT32_C(50157827), mix, {0}},
};

#define ELEMENTS(array) (sizeof(array) / sizeof((array)[0]))

static GDExtensionClassCallVirtual find_virtual(const VirtualMethod *methods, size_t count,
    GDExtensionConstStringNamePtr name, uint32_t hash) {
    for (size_t i = 0; i < count; ++i) {
        if (hash != methods[i].hash) continue;
        GDExtensionBool equal = 0;
        same_name(name, &methods[i].name, &equal);
        if (equal) return methods[i].callback;
    }
    return NULL;
}

static GDExtensionClassCallVirtual stream_virtual(void *data, GDExtensionConstStringNamePtr name, uint32_t hash) {
    (void)data;
    return find_virtual(stream_methods, ELEMENTS(stream_methods), name, hash);
}

static GDExtensionClassCallVirtual playback_virtual(void *data, GDExtensionConstStringNamePtr name, uint32_t hash) {
    (void)data;
    return find_virtual(playback_methods, ELEMENTS(playback_methods), name, hash);
}

enum { module_argument_count = 4 };

static int configure(MusicStream *stream, const GodotString *value,
    int64_t loop_start, int64_t loop_end, int64_t repeats) {
    const GDExtensionInt size = godot.string_to_utf8_chars(value, NULL, 0);
    if (size <= 0 || (uint64_t)size >= SIZE_MAX) return invalid_input;
    char *path = malloc((size_t)size + 1);
    if (!path) return no_context;
    godot.string_to_utf8_chars(value, path, size);
    path[size] = '\0';
    xmp_context context = NULL;
    int64_t length = 0;
    int status = open_context(path, &context, &length);
    if (status != 0) {
        free(path);
        return status;
    }
    clear_stream(stream);
    stream->context = context;
    stream->path = path;
    stream->tracker_frames = length;
    loop_start = loop_start >= 0 && loop_start < length ? loop_start : 0;
    loop_end = loop_end > loop_start && loop_end < length ? loop_end : length;
    stream->tracker_settings = (PcmSettings){source_rate, 0, loop_start, loop_end, repeats};
    return 0;
}

static void configure_call(void *method, GDExtensionClassInstancePtr self, const GDExtensionConstVariantPtr *args,
    GDExtensionInt count, GDExtensionVariantPtr out, GDExtensionCallError *error) {
    (void)method;
    if (count != module_argument_count) {
        error->error = count < module_argument_count
            ? GDEXTENSION_CALL_ERROR_TOO_FEW_ARGUMENTS : GDEXTENSION_CALL_ERROR_TOO_MANY_ARGUMENTS;
        error->expected = module_argument_count;
        return;
    }
    if (godot.variant_get_type(args[0]) != GDEXTENSION_VARIANT_TYPE_STRING) {
        *error = (GDExtensionCallError){GDEXTENSION_CALL_ERROR_INVALID_ARGUMENT, 0, GDEXTENSION_VARIANT_TYPE_STRING};
        return;
    }
    int64_t values[module_argument_count - 1];
    for (int i = 1; i < module_argument_count; ++i) {
        if (godot.variant_get_type(args[i]) != GDEXTENSION_VARIANT_TYPE_INT) {
            *error = (GDExtensionCallError){GDEXTENSION_CALL_ERROR_INVALID_ARGUMENT, i, GDEXTENSION_VARIANT_TYPE_INT};
            return;
        }
        read_integer(&values[i - 1], (GDExtensionVariantPtr)args[i]);
    }
    GodotString path;
    read_string(&path, (GDExtensionVariantPtr)args[0]);
    int64_t status = configure(self, &path, values[0], values[1], values[2]);
    destroy_string(&path);
    write_integer(out, &status);
}

static void configure_ptrcall(void *method, GDExtensionClassInstancePtr self,
    const GDExtensionConstTypePtr *args, GDExtensionTypePtr out) {
    (void)method;
    *(int64_t *)out = configure(self, args[0], *(const int64_t *)args[1],
        *(const int64_t *)args[2], *(const int64_t *)args[3]);
}

static int configure_packed_music(MusicStream *stream, GodotBytes *bytes, PcmSettings settings,
    bool flac, bool has_declared, int64_t declared_arg) {
    int64_t size = 0;
    packed_bytes_size(bytes, NULL, &size, 0);
    if (size < 0 || size > INT32_MAX || settings.repeats < -1) return invalid_input;
    if (size == 0 && (flac || !has_declared || declared_arg <= 0)) return invalid_input;
    const uint8_t *data = size > 0 ? godot.packed_byte_array_operator_index_const(bytes, 0) : NULL;
    int64_t frame_count, declared;
    bool truncated = false;
    AudioFrame *frames = NULL;
    if (flac) {
        FlacPcm pcm;
        if (!ikemen_decode_flac(data, (size_t)size, &pcm)) return invalid_input;
        frames = pcm.frames;
        frame_count = (int64_t)pcm.frame_count;
        declared = (int64_t)pcm.declared_frames;
        truncated = pcm.truncated;
        settings.sample_rate = pcm.sample_rate;
        if (settings.start_frame < 0) settings.start_frame = 0;
        if (settings.start_frame > declared) settings.start_frame = declared;
        if (settings.loop_start < 0 || settings.loop_start >= declared) settings.loop_start = 0;
        if (settings.loop_end <= settings.loop_start || settings.loop_end > declared) settings.loop_end = declared;
    } else {
        frame_count = size / sizeof(AudioFrame);
        declared = has_declared ? declared_arg : frame_count;
        if (size % sizeof(AudioFrame) || declared < frame_count || settings.sample_rate <= 0 || settings.sample_rate > INT32_MAX ||
            settings.start_frame < 0 || settings.start_frame > declared || settings.loop_start < 0 ||
            settings.loop_end <= settings.loop_start || settings.loop_end > declared) return invalid_input;
        if (size > 0) {
            frames = malloc((size_t)size);
            if (!frames) return no_context;
            memcpy(frames, data, (size_t)size);
        }
    }

    PcmClip *clip = malloc(sizeof(PcmClip));
    if (!clip) {
        free(frames);
        return no_context;
    }
    atomic_init(&clip->references, 1);
    clip->settings = settings;
    clip->frame_count = frame_count;
    clip->declared_frames = declared;
    clip->truncated = truncated;
    clip->frames = frames;
    clear_stream(stream);
    stream->clip = clip;
    return 0;
}

enum { pcm_argument_count = 7 };
typedef struct { int argument_count; bool flac; bool has_declared; } PackedMusicMethod;
static const PackedMusicMethod pcm_method = {pcm_argument_count - 1, false, false};
static const PackedMusicMethod pcm_declared_method = {pcm_argument_count, false, true};
static const PackedMusicMethod flac_method = {pcm_argument_count - 2, true, false};

static void configure_packed_call(void *method, GDExtensionClassInstancePtr self, const GDExtensionConstVariantPtr *args,
    GDExtensionInt count, GDExtensionVariantPtr out, GDExtensionCallError *error) {
    const PackedMusicMethod *source = method;
    if (count != source->argument_count) {
        error->error = count < source->argument_count ? GDEXTENSION_CALL_ERROR_TOO_FEW_ARGUMENTS : GDEXTENSION_CALL_ERROR_TOO_MANY_ARGUMENTS;
        error->expected = source->argument_count;
        return;
    }
    for (int i = 0; i < source->argument_count; ++i) {
        GDExtensionVariantType type = i == 0 ? GDEXTENSION_VARIANT_TYPE_PACKED_BYTE_ARRAY : GDEXTENSION_VARIANT_TYPE_INT;
        if (godot.variant_get_type(args[i]) != type) {
            *error = (GDExtensionCallError){GDEXTENSION_CALL_ERROR_INVALID_ARGUMENT, i, type};
            return;
        }
    }

    GodotBytes bytes;
    int64_t values[pcm_argument_count - 1] = {0};
    read_bytes(&bytes, (GDExtensionVariantPtr)args[0]);
    int first = source->flac ? 1 : 0; /* FLAC provides the sample rate in its frame headers. */
    for (int i = 1; i < source->argument_count; ++i) read_integer(&values[first + i - 1], (GDExtensionVariantPtr)args[i]);
    PcmSettings settings = {values[0], values[1], values[2], values[3], values[4]};
    int64_t status = configure_packed_music(self, &bytes, settings, source->flac, source->has_declared, values[5]);
    destroy_bytes(&bytes);
    write_integer(out, &status);
}

static void configure_packed_ptrcall(void *method, GDExtensionClassInstancePtr self,
    const GDExtensionConstTypePtr *args, GDExtensionTypePtr out) {
    const PackedMusicMethod *source = method;
    int64_t values[pcm_argument_count - 1] = {0};
    int first = source->flac ? 1 : 0;
    for (int i = 1; i < source->argument_count; ++i) values[first + i - 1] = *(const int64_t *)args[i];
    PcmSettings settings = {values[0], values[1], values[2], values[3], values[4]};
    *(int64_t *)out = configure_packed_music(self, (GodotBytes *)args[0], settings, source->flac, source->has_declared, values[5]);
}

enum { modify_arg_count = 4, modify_position = 1, modify_start = 2, modify_end = 4 };

/* The host holds AudioServer.lock while moving the active source and editing its interval. */
static int64_t modify_pcm(MusicPlayback *playback, const int64_t values[modify_arg_count]) {
    int64_t flags = values[0];
    if (!playback->clip) {
        if (!playback->context) return invalid_input;
        // Go's tracker Seek is a no-op; only its enclosing looper metadata changes.
        if (flags & modify_start) playback->loop_start = values[2];
        if (flags & modify_end) playback->loop_end = values[3];
        return 0;
    }
    int64_t length = playback->clip->declared_frames;
    if (flags & (modify_start | modify_end)) {
        int64_t start = flags & modify_start ? values[2] : playback->loop_start;
        int64_t end = flags & modify_end ? values[3] : playback->loop_end;
        playback->loop_start = start >= 0 && start < length ? start : 0;
        playback->loop_end = end > playback->loop_start && end <= length ? end : length;
    }
    if ((flags & modify_position) && length > 0) {
        int64_t frame = values[1] >= 0 && values[1] <= length ? values[1] : 0;
        if (!playback->started) playback->start_frame = frame;
        else {
            atomic_store_explicit(&playback->next_frame, frame, memory_order_relaxed);
            playback->drain_frames = 0;
            godot.object_method_bind_ptrcall(begin_resample, playback->object, NULL, NULL);
        }
    }
    return 0;
}

static void modify_pcm_call(void *method, GDExtensionClassInstancePtr self, const GDExtensionConstVariantPtr *args,
    GDExtensionInt count, GDExtensionVariantPtr out, GDExtensionCallError *error) {
    (void)method;
    if (count != modify_arg_count) {
        error->error = count < modify_arg_count ? GDEXTENSION_CALL_ERROR_TOO_FEW_ARGUMENTS : GDEXTENSION_CALL_ERROR_TOO_MANY_ARGUMENTS;
        error->expected = modify_arg_count;
        return;
    }
    int64_t values[modify_arg_count];
    for (int i = 0; i < modify_arg_count; ++i) {
        if (godot.variant_get_type(args[i]) != GDEXTENSION_VARIANT_TYPE_INT) {
            *error = (GDExtensionCallError){GDEXTENSION_CALL_ERROR_INVALID_ARGUMENT, i, GDEXTENSION_VARIANT_TYPE_INT};
            return;
        }
        read_integer(&values[i], (GDExtensionVariantPtr)args[i]);
    }
    int64_t status = modify_pcm(self, values);
    write_integer(out, &status);
}

static void modify_pcm_ptrcall(void *method, GDExtensionClassInstancePtr self,
    const GDExtensionConstTypePtr *args, GDExtensionTypePtr out) {
    (void)method;
    int64_t values[modify_arg_count];
    for (int i = 0; i < modify_arg_count; ++i) values[i] = *(const int64_t *)args[i];
    *(int64_t *)out = modify_pcm(self, values);
}

/* AudioServer.lock excludes the mix callback and interval edits for the entire host read. */
static int64_t read_pcm(const MusicPlayback *playback, int64_t field) {
    if (!playback->clip && !playback->context) return -1;
    switch (field) {
        case 0: return playback->clip ? playback->clip->declared_frames : playback->tracker_frames;
        case 1: // Ikemen GO's xmStreamer.Position returns zero even after decoding.
            return !playback->clip ? 0 : playback->started
                ? atomic_load_explicit(&playback->next_frame, memory_order_relaxed) : playback->start_frame;
        case 2: return playback->loop_start;
        case 3: return playback->loop_end;
        case 4: return playback->remaining_repeats;
        default: return -1;
    }
}

static void read_pcm_call(void *method, GDExtensionClassInstancePtr self, const GDExtensionConstVariantPtr *args,
    GDExtensionInt count, GDExtensionVariantPtr out, GDExtensionCallError *error) {
    (void)method;
    if (count != 1) {
        error->error = count < 1 ? GDEXTENSION_CALL_ERROR_TOO_FEW_ARGUMENTS : GDEXTENSION_CALL_ERROR_TOO_MANY_ARGUMENTS;
        error->expected = 1;
        return;
    }
    if (godot.variant_get_type(args[0]) != GDEXTENSION_VARIANT_TYPE_INT) {
        *error = (GDExtensionCallError){GDEXTENSION_CALL_ERROR_INVALID_ARGUMENT, 0, GDEXTENSION_VARIANT_TYPE_INT};
        return;
    }
    int64_t field;
    read_integer(&field, (GDExtensionVariantPtr)args[0]);
    int64_t result = read_pcm(self, field);
    write_integer(out, &result);
}

static void read_pcm_ptrcall(void *method, GDExtensionClassInstancePtr self,
    const GDExtensionConstTypePtr *args, GDExtensionTypePtr out) {
    (void)method;
    *(int64_t *)out = read_pcm(self, *(const int64_t *)args[0]);
}

static GodotString godot_name(const char *text) {
    GodotString name;
    godot.string_name_new_with_latin1_chars(&name, text, 0);
    return name;
}

static GDExtensionMethodBindPtr bind_method(const char *type, const char *method, uint32_t hash) {
    GodotString class_name = godot_name(type), method_name = godot_name(method);
    GDExtensionMethodBindPtr result = godot.classdb_get_method_bind(&class_name, &method_name, hash);
    destroy_name(&method_name);
    destroy_name(&class_name);
    return result;
}

typedef struct { const char *name; GDExtensionVariantType type; } MethodArgument;

static void register_music_method(GodotString *owner, const char *text,
    GDExtensionClassMethodCall call, GDExtensionClassMethodPtrCall ptrcall,
    const MethodArgument *arguments, uint32_t count, const PackedMusicMethod *source) {
    GodotString name = godot_name(text);
    GodotString empty_name = godot_name("");
    GodotString empty_string;
    godot.string_new_with_utf8_chars(&empty_string, "");
    GDExtensionPropertyInfo result = {GDEXTENSION_VARIANT_TYPE_INT, &empty_name, &empty_name, 0, &empty_string, 0};
    GodotString names[pcm_argument_count];
    GDExtensionPropertyInfo info[pcm_argument_count];
    GDExtensionClassMethodArgumentMetadata metadata[pcm_argument_count] = {0};
    for (uint32_t i = 0; i < count; ++i) {
        names[i] = godot_name(arguments[i].name);
        info[i] = (GDExtensionPropertyInfo){arguments[i].type, &names[i], &empty_name, 0, &empty_string, 0};
    }
    const GDExtensionClassMethodInfo method = {
        .name = &name, .method_userdata = (void *)source, .call_func = call, .ptrcall_func = ptrcall,
        .method_flags = GDEXTENSION_METHOD_FLAGS_DEFAULT, .has_return_value = 1, .return_value_info = &result,
        .return_value_metadata = GDEXTENSION_METHOD_ARGUMENT_METADATA_INT_IS_INT64,
        .argument_count = count, .arguments_info = info, .arguments_metadata = metadata,
    };
    godot.classdb_register_extension_class_method(library, owner, &method);
    for (uint32_t i = 0; i < count; ++i) destroy_name(&names[i]);
    destroy_string(&empty_string);
    destroy_name(&empty_name);
    destroy_name(&name);
}

void ikemen_music_register(void) {
    destroy_name = godot.variant_get_ptr_destructor(GDEXTENSION_VARIANT_TYPE_STRING_NAME);
    destroy_string = godot.variant_get_ptr_destructor(GDEXTENSION_VARIANT_TYPE_STRING);
    destroy_bytes = godot.variant_get_ptr_destructor(GDEXTENSION_VARIANT_TYPE_PACKED_BYTE_ARRAY);
    same_name = godot.variant_get_ptr_operator_evaluator(GDEXTENSION_VARIANT_OP_EQUAL,
        GDEXTENSION_VARIANT_TYPE_STRING_NAME, GDEXTENSION_VARIANT_TYPE_STRING_NAME);
    read_string = godot.get_variant_to_type_constructor(GDEXTENSION_VARIANT_TYPE_STRING);
    read_bytes = godot.get_variant_to_type_constructor(GDEXTENSION_VARIANT_TYPE_PACKED_BYTE_ARRAY);
    read_integer = godot.get_variant_to_type_constructor(GDEXTENSION_VARIANT_TYPE_INT);
    write_integer = godot.get_variant_from_type_constructor(GDEXTENSION_VARIANT_TYPE_INT);
    GodotString size = godot_name("size");
    packed_bytes_size = godot.variant_get_ptr_builtin_method(GDEXTENSION_VARIANT_TYPE_PACKED_BYTE_ARRAY, &size,
        UINT32_C(3173160232));
    destroy_name(&size);
    notification = bind_method("Object", "notification", UINT32_C(4023243586));
    unreference = bind_method("RefCounted", "unreference", UINT32_C(2240911060));
    begin_resample = bind_method("AudioStreamPlaybackResampled", "begin_resample", UINT32_C(3218959716));
    stream_name = godot_name("IkemenMusicStream");
    stream_base = godot_name("AudioStream");
    playback_name = godot_name("IkemenMusicPlayback");
    playback_base = godot_name("AudioStreamPlaybackResampled");
    for (size_t i = 0; i < ELEMENTS(stream_methods); ++i) stream_methods[i].name = godot_name(stream_methods[i].text);
    for (size_t i = 0; i < ELEMENTS(playback_methods); ++i) playback_methods[i].name = godot_name(playback_methods[i].text);
    const GDExtensionClassCreationInfo6 playback = {
        .is_exposed = 1, .create_instance_func = create_playback, .free_instance_func = free_playback, .get_virtual_func = playback_virtual,
    };
    const GDExtensionClassCreationInfo6 stream = {
        .is_exposed = 1, .create_instance_func = create_stream, .free_instance_func = free_stream, .get_virtual_func = stream_virtual,
    };
    godot.classdb_register_extension_class6(library, &playback_name, &playback_base, &playback);
    godot.classdb_register_extension_class6(library, &stream_name, &stream_base, &stream);
    const MethodArgument module_arguments[] = {
        {"path", GDEXTENSION_VARIANT_TYPE_STRING}, {"loop_start", GDEXTENSION_VARIANT_TYPE_INT},
        {"loop_end", GDEXTENSION_VARIANT_TYPE_INT}, {"repeats", GDEXTENSION_VARIANT_TYPE_INT},
    };
    const MethodArgument pcm_arguments[] = {
        {"frames", GDEXTENSION_VARIANT_TYPE_PACKED_BYTE_ARRAY}, {"sample_rate", GDEXTENSION_VARIANT_TYPE_INT},
        {"start_frame", GDEXTENSION_VARIANT_TYPE_INT}, {"loop_start", GDEXTENSION_VARIANT_TYPE_INT},
        {"loop_end", GDEXTENSION_VARIANT_TYPE_INT}, {"repeats", GDEXTENSION_VARIANT_TYPE_INT},
        {"declared_frames", GDEXTENSION_VARIANT_TYPE_INT},
    };
    const MethodArgument flac_arguments[] = {
        {"data", GDEXTENSION_VARIANT_TYPE_PACKED_BYTE_ARRAY},
        pcm_arguments[2], pcm_arguments[3], pcm_arguments[4], pcm_arguments[5],
    };
    const MethodArgument modify_arguments[] = {
        {"fields", GDEXTENSION_VARIANT_TYPE_INT}, {"position", GDEXTENSION_VARIANT_TYPE_INT},
        pcm_arguments[3], pcm_arguments[4],
    };
    register_music_method(&stream_name, "open_module", configure_call, configure_ptrcall, module_arguments, ELEMENTS(module_arguments), NULL);
    register_music_method(&stream_name, "open_pcm", configure_packed_call, configure_packed_ptrcall, pcm_arguments, ELEMENTS(pcm_arguments) - 1, &pcm_method);
    register_music_method(&stream_name, "open_pcm_declared", configure_packed_call, configure_packed_ptrcall, pcm_arguments, ELEMENTS(pcm_arguments), &pcm_declared_method);
    register_music_method(&stream_name, "open_flac", configure_packed_call, configure_packed_ptrcall, flac_arguments, ELEMENTS(flac_arguments), &flac_method);
    register_music_method(&playback_name, "modify_pcm", modify_pcm_call, modify_pcm_ptrcall, modify_arguments, ELEMENTS(modify_arguments), NULL);
    const MethodArgument read_arguments[] = {{"field", GDEXTENSION_VARIANT_TYPE_INT}};
    register_music_method(&playback_name, "read_pcm", read_pcm_call, read_pcm_ptrcall, read_arguments, ELEMENTS(read_arguments), NULL);
}

void ikemen_music_unregister(void) {
    godot.classdb_unregister_extension_class(library, &stream_name);
    godot.classdb_unregister_extension_class(library, &playback_name);
    for (size_t i = 0; i < ELEMENTS(playback_methods); ++i) destroy_name(&playback_methods[i].name);
    for (size_t i = 0; i < ELEMENTS(stream_methods); ++i) destroy_name(&stream_methods[i].name);
    destroy_name(&playback_base);
    destroy_name(&playback_name);
    destroy_name(&stream_base);
    destroy_name(&stream_name);
}

GDExtensionBool ikemen_music_resolve(GDExtensionInterfaceGetProcAddress resolve, GDExtensionClassLibraryPtr class_library) {
#define LOAD(field, Type) \
    godot.field = (GDExtensionInterface##Type)resolve(#field); \
    if (!godot.field) return 0;
    LOAD(string_name_new_with_latin1_chars, StringNameNewWithLatin1Chars)
    LOAD(string_new_with_utf8_chars, StringNewWithUtf8Chars)
    LOAD(string_to_utf8_chars, StringToUtf8Chars)
    LOAD(variant_get_ptr_operator_evaluator, VariantGetPtrOperatorEvaluator)
    LOAD(variant_get_ptr_destructor, VariantGetPtrDestructor)
    LOAD(variant_get_ptr_builtin_method, VariantGetPtrBuiltinMethod)
    LOAD(packed_byte_array_operator_index_const, PackedByteArrayOperatorIndexConst)
    LOAD(classdb_get_method_bind, ClassdbGetMethodBind)
    LOAD(classdb_register_extension_class6, ClassdbRegisterExtensionClass6)
    LOAD(classdb_unregister_extension_class, ClassdbUnregisterExtensionClass)
    LOAD(classdb_register_extension_class_method, ClassdbRegisterExtensionClassMethod)
    LOAD(classdb_construct_object3, ClassdbConstructObject3)
    LOAD(object_set_instance, ObjectSetInstance)
    LOAD(object_method_bind_ptrcall, ObjectMethodBindPtrcall)
    LOAD(object_destroy, ObjectDestroy)
    LOAD(ref_set_object, RefSetObject)
    LOAD(get_variant_to_type_constructor, GetVariantToTypeConstructor)
    LOAD(get_variant_from_type_constructor, GetVariantFromTypeConstructor)
    LOAD(variant_get_type, VariantGetType)
#undef LOAD
    library = class_library;
    return 1;
}
