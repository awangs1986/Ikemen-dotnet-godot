/* Godot 4.7.2 public GDExtension ABI. The mix callback only touches native PCM and state. */
#include "gdextension_interface.h"
#include "sfx_normalizer.h"
#include "../Music/music_stream.h"

#include <limits.h>
#include <math.h>
#include <stdint.h>
#include <stdatomic.h>
#include <stdlib.h>
#include <string.h>

#if defined(_WIN32)
#define IKEMEN_EXPORT __declspec(dllexport)
#else
#define IKEMEN_EXPORT __attribute__((visibility("default")))
#endif

_Static_assert(sizeof(void *) == 8, "The Godot SFX extension uses the 64-bit Godot ABI.");
_Static_assert(sizeof(SfxFrame) == 2 * sizeof(float), "The Godot AudioFrame has two adjacent floats.");
_Static_assert(sizeof(double) == sizeof(unsigned long long), "The atomic gain word must hold a double.");
_Static_assert(ATOMIC_LLONG_LOCK_FREE == 2, "The mixer may not take a lock while reading settings.");

/* String/StringName each occupy one pointer in the Godot 4.7.2 64-bit API dump. */
typedef struct { uintptr_t storage; } GodotString;

typedef struct {
    atomic_uint references;
    atomic_ullong sequence;
    atomic_ullong gain_bits;
    atomic_ullong rate_and_enabled;
} PublishedSettings;

typedef struct {
    PublishedSettings *published;
    unsigned long long sequence;
    SfxSettings settings;
    SfxNormalizer normalizer;
} SfxEffectInstance;

static const SfxSettings default_settings = {false, .5, 44100};
static GDExtensionClassLibraryPtr library;
static GodotString effect_class, audio_effect_class, instance_class, audio_instance_class;
static GodotString instantiate_method, process_method, process_silence_method;
static GDExtensionMethodBindPtr notification, unreference;
static GDExtensionPtrOperatorEvaluator same_name;
static GDExtensionPtrDestructor destroy_name, destroy_string;
static GDExtensionTypeFromVariantConstructorFunc read_bool, read_float, read_int;

static struct {
    GDExtensionInterfaceStringNameNewWithLatin1Chars string_name_new_with_latin1_chars;
    GDExtensionInterfaceStringNewWithUtf8Chars string_new_with_utf8_chars;
    GDExtensionInterfaceVariantGetPtrOperatorEvaluator variant_get_ptr_operator_evaluator;
    GDExtensionInterfaceVariantGetPtrDestructor variant_get_ptr_destructor;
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
    GDExtensionInterfaceVariantGetType variant_get_type;
} godot;

static unsigned long long double_bits(double value) {
    unsigned long long bits;
    memcpy(&bits, &value, sizeof(bits));
    return bits;
}

static unsigned long long settings_flags(SfxSettings settings) {
    return ((unsigned long long)settings.mix_rate << 1) | settings.enabled;
}

static PublishedSettings *create_settings(void) {
    PublishedSettings *settings = malloc(sizeof(*settings));
    if (!settings) return NULL;
    atomic_init(&settings->references, 1);
    atomic_init(&settings->sequence, 0);
    atomic_init(&settings->gain_bits, double_bits(default_settings.wav_gain));
    atomic_init(&settings->rate_and_enabled, settings_flags(default_settings));
    return settings;
}

static void retain_settings(PublishedSettings *settings) {
    atomic_fetch_add_explicit(&settings->references, 1, memory_order_relaxed);
}

static void release_settings(PublishedSettings *settings) {
    if (atomic_fetch_sub_explicit(&settings->references, 1, memory_order_acq_rel) == 1) free(settings);
}

static void publish_settings(PublishedSettings *shared, SfxSettings settings) {
    /* Serialize publishers outside the mixer. Odd sequences identify an update in progress. */
    unsigned long long sequence;
    do {
        sequence = atomic_load(&shared->sequence);
    } while ((sequence & 1) || !atomic_compare_exchange_weak(&shared->sequence, &sequence, sequence + 1));
    atomic_store(&shared->gain_bits, double_bits(settings.wav_gain));
    atomic_store(&shared->rate_and_enabled, settings_flags(settings));
    atomic_store(&shared->sequence, sequence + 2);
}

static void update_settings(SfxEffectInstance *instance) {
    PublishedSettings *shared = instance->published;
    unsigned long long sequence = atomic_load(&shared->sequence);
    if ((sequence & 1) || sequence == instance->sequence) return;
    /* No mixer retry: keep the previous coherent settings if a publication overlaps this block. */
    unsigned long long bits = atomic_load(&shared->gain_bits);
    unsigned long long flags = atomic_load(&shared->rate_and_enabled);
    if (atomic_load(&shared->sequence) != sequence) return;
    memcpy(&instance->settings.wav_gain, &bits, sizeof(bits));
    instance->settings.mix_rate = (int)(flags >> 1);
    instance->settings.enabled = (flags & 1) != 0;
    instance->sequence = sequence;
}

static void postinitialize(GDExtensionObjectPtr object) {
    int64_t what = 0; /* Object.NOTIFICATION_POSTINITIALIZE */
    GDExtensionBool reversed = 0;
    const GDExtensionConstTypePtr args[] = {&what, &reversed};
    godot.object_method_bind_ptrcall(notification, object, args, NULL);
}

static GDExtensionObjectPtr create_effect(void *data, GDExtensionBool notify) {
    (void)data;
    PublishedSettings *settings = create_settings();
    if (!settings) return NULL;
    GDExtensionObjectPtr object = godot.classdb_construct_object3(&audio_effect_class);
    if (!object) {
        release_settings(settings);
        return NULL;
    }
    godot.object_set_instance(object, &effect_class, settings);
    if (notify) postinitialize(object);
    return object;
}

static void free_effect(void *data, GDExtensionClassInstancePtr self) {
    (void)data;
    release_settings(self);
}

static GDExtensionObjectPtr create_instance(void *data, GDExtensionBool notify) {
    PublishedSettings *settings = data;
    SfxEffectInstance *instance = malloc(sizeof(*instance));
    if (!instance) return NULL;
    if (settings) retain_settings(settings);
    else settings = create_settings();
    if (!settings) {
        free(instance);
        return NULL;
    }
    GDExtensionObjectPtr object = godot.classdb_construct_object3(&audio_instance_class);
    if (!object) {
        release_settings(settings);
        free(instance);
        return NULL;
    }
    instance->published = settings;
    instance->sequence = 0;
    instance->settings = default_settings;
    sfx_normalizer_init(&instance->normalizer);
    update_settings(instance);
    godot.object_set_instance(object, &instance_class, instance);
    if (notify) postinitialize(object);
    return object;
}

static void free_instance(void *data, GDExtensionClassInstancePtr self) {
    (void)data;
    SfxEffectInstance *instance = self;
    release_settings(instance->published);
    free(instance);
}

static void instantiate(GDExtensionClassInstancePtr self, const GDExtensionConstTypePtr *args, GDExtensionTypePtr out) {
    (void)args;
    GDExtensionObjectPtr object = create_instance(self, 1);
    if (!object) return;
    godot.ref_set_object(out, object);
    /* Release the construction reference after transferring ownership to the engine's Ref. */
    GDExtensionBool destroy = 0;
    godot.object_method_bind_ptrcall(unreference, object, NULL, &destroy);
    if (destroy) godot.object_destroy(object);
}

static void process(GDExtensionClassInstancePtr self, const GDExtensionConstTypePtr *args, GDExtensionTypePtr out) {
    (void)out;
    SfxEffectInstance *instance = self;
    const SfxFrame *source;
    SfxFrame *destination;
    memcpy(&source, args[0], sizeof(source));
    memcpy(&destination, args[1], sizeof(destination));
    int64_t frames = *(const int64_t *)args[2];
    if (frames <= 0) return;
    update_settings(instance);
    sfx_normalizer_process(&instance->normalizer, instance->settings, source, destination, (size_t)frames);
}

static void process_silence(GDExtensionClassInstancePtr self, const GDExtensionConstTypePtr *args, GDExtensionTypePtr out) {
    (void)self;
    (void)args;
    *(GDExtensionBool *)out = 1;
}

static int method_matches(GDExtensionConstStringNamePtr name, const GodotString *expected) {
    GDExtensionBool equal = 0;
    same_name(name, expected, &equal);
    return equal;
}

static GDExtensionClassCallVirtual effect_virtual(void *data, GDExtensionConstStringNamePtr name, uint32_t hash) {
    (void)data;
    if (hash == UINT32_C(1659796816) && method_matches(name, &instantiate_method)) return instantiate;
    return NULL;
}

static GDExtensionClassCallVirtual instance_virtual(void *data, GDExtensionConstStringNamePtr name, uint32_t hash) {
    (void)data;
    if (hash == UINT32_C(1649997291) && method_matches(name, &process_method)) return process;
    if (hash == UINT32_C(36873697) && method_matches(name, &process_silence_method)) return process_silence;
    return NULL;
}

static const GDExtensionVariantType configure_types[] = {
    GDEXTENSION_VARIANT_TYPE_BOOL, GDEXTENSION_VARIANT_TYPE_FLOAT, GDEXTENSION_VARIANT_TYPE_INT,
};

static bool valid_gain(double gain) { return isfinite(gain) && gain >= 0; }
static bool valid_rate(int64_t rate) { return rate > 0 && rate <= INT_MAX; }

static void configure(void *method, GDExtensionClassInstancePtr self, const GDExtensionConstVariantPtr *args,
    GDExtensionInt count, GDExtensionVariantPtr result, GDExtensionCallError *error) {
    (void)method;
    (void)result;
    if (count != 3) {
        error->error = count < 3 ? GDEXTENSION_CALL_ERROR_TOO_FEW_ARGUMENTS : GDEXTENSION_CALL_ERROR_TOO_MANY_ARGUMENTS;
        error->expected = 3;
        return;
    }
    for (int i = 0; i < 3; ++i) {
        if (godot.variant_get_type(args[i]) != configure_types[i]) {
            *error = (GDExtensionCallError){GDEXTENSION_CALL_ERROR_INVALID_ARGUMENT, i, configure_types[i]};
            return;
        }
    }
    GDExtensionBool enabled;
    double gain;
    int64_t rate;
    read_bool(&enabled, (GDExtensionVariantPtr)args[0]);
    read_float(&gain, (GDExtensionVariantPtr)args[1]);
    read_int(&rate, (GDExtensionVariantPtr)args[2]);
    if (!valid_gain(gain) || !valid_rate(rate)) {
        int index = !valid_gain(gain) ? 1 : 2;
        *error = (GDExtensionCallError){GDEXTENSION_CALL_ERROR_INVALID_ARGUMENT, index, configure_types[index]};
        return;
    }
    publish_settings(self, (SfxSettings){enabled != 0, gain, (int)rate});
}

static void configure_ptrcall(void *method, GDExtensionClassInstancePtr self, const GDExtensionConstTypePtr *args,
    GDExtensionTypePtr result) {
    (void)method;
    (void)result;
    GDExtensionBool enabled = *(const GDExtensionBool *)args[0];
    double gain = *(const double *)args[1];
    int64_t rate = *(const int64_t *)args[2];
    if (valid_gain(gain) && valid_rate(rate)) publish_settings(self, (SfxSettings){enabled != 0, gain, (int)rate});
}

static GodotString name(const char *value) {
    GodotString result;
    godot.string_name_new_with_latin1_chars(&result, value, 0);
    return result;
}

static void register_configure(void) {
    GodotString method = name("configure");
    GodotString empty_name = name("");
    GodotString empty_string;
    godot.string_new_with_utf8_chars(&empty_string, "");
    GodotString argument_names[] = {name("enabled"), name("wav_gain"), name("mix_rate")};
    GDExtensionPropertyInfo arguments[3];
    for (int i = 0; i < 3; ++i) {
        arguments[i] = (GDExtensionPropertyInfo){configure_types[i], &argument_names[i], &empty_name, 0, &empty_string, 0};
    }
    GDExtensionClassMethodArgumentMetadata metadata[] = {GDEXTENSION_METHOD_ARGUMENT_METADATA_NONE,
        GDEXTENSION_METHOD_ARGUMENT_METADATA_REAL_IS_DOUBLE, GDEXTENSION_METHOD_ARGUMENT_METADATA_INT_IS_INT64};
    GDExtensionClassMethodInfo info = {
        .name = &method,
        .call_func = configure,
        .ptrcall_func = configure_ptrcall,
        .method_flags = GDEXTENSION_METHOD_FLAGS_DEFAULT,
        .argument_count = 3,
        .arguments_info = arguments,
        .arguments_metadata = metadata,
    };
    godot.classdb_register_extension_class_method(library, &effect_class, &info);
    for (int i = 0; i < 3; ++i) destroy_name(&argument_names[i]);
    destroy_string(&empty_string);
    destroy_name(&empty_name);
    destroy_name(&method);
}

static GDExtensionMethodBindPtr bind_method(const char *type, const char *method, uint32_t hash) {
    GodotString type_name = name(type);
    GodotString method_name = name(method);
    GDExtensionMethodBindPtr result = godot.classdb_get_method_bind(&type_name, &method_name, hash);
    destroy_name(&method_name);
    destroy_name(&type_name);
    return result;
}

static void initialize(void *data, GDExtensionInitializationLevel level) {
    (void)data;
    if (level != GDEXTENSION_INITIALIZATION_SCENE) return;
    destroy_name = godot.variant_get_ptr_destructor(GDEXTENSION_VARIANT_TYPE_STRING_NAME);
    destroy_string = godot.variant_get_ptr_destructor(GDEXTENSION_VARIANT_TYPE_STRING);
    same_name = godot.variant_get_ptr_operator_evaluator(GDEXTENSION_VARIANT_OP_EQUAL,
        GDEXTENSION_VARIANT_TYPE_STRING_NAME, GDEXTENSION_VARIANT_TYPE_STRING_NAME);
    read_bool = godot.get_variant_to_type_constructor(GDEXTENSION_VARIANT_TYPE_BOOL);
    read_float = godot.get_variant_to_type_constructor(GDEXTENSION_VARIANT_TYPE_FLOAT);
    read_int = godot.get_variant_to_type_constructor(GDEXTENSION_VARIANT_TYPE_INT);
    notification = bind_method("Object", "notification", UINT32_C(4023243586));
    unreference = bind_method("RefCounted", "unreference", UINT32_C(2240911060));
    effect_class = name("IkemenSfxEffect");
    audio_effect_class = name("AudioEffect");
    instance_class = name("IkemenSfxEffectInstance");
    audio_instance_class = name("AudioEffectInstance");
    instantiate_method = name("_instantiate");
    process_method = name("_process");
    process_silence_method = name("_process_silence");

    const GDExtensionClassCreationInfo6 instance_info = {
        .create_instance_func = create_instance,
        .free_instance_func = free_instance,
        .get_virtual_func = instance_virtual,
    };
    godot.classdb_register_extension_class6(library, &instance_class, &audio_instance_class, &instance_info);
    const GDExtensionClassCreationInfo6 effect_info = {
        .is_exposed = 1,
        .create_instance_func = create_effect,
        .free_instance_func = free_effect,
        .get_virtual_func = effect_virtual,
    };
    godot.classdb_register_extension_class6(library, &effect_class, &audio_effect_class, &effect_info);
    register_configure();
    ikemen_music_register();
}

static void terminate(void *data, GDExtensionInitializationLevel level) {
    (void)data;
    if (level != GDEXTENSION_INITIALIZATION_SCENE) return;
    ikemen_music_unregister();
    godot.classdb_unregister_extension_class(library, &effect_class);
    godot.classdb_unregister_extension_class(library, &instance_class);
    destroy_name(&process_silence_method);
    destroy_name(&process_method);
    destroy_name(&instantiate_method);
    destroy_name(&audio_instance_class);
    destroy_name(&instance_class);
    destroy_name(&audio_effect_class);
    destroy_name(&effect_class);
}

IKEMEN_EXPORT GDExtensionBool ikemen_sfx_library_init(GDExtensionInterfaceGetProcAddress resolve,
    GDExtensionClassLibraryPtr class_library, GDExtensionInitialization *out) {
#define LOAD(field, Type) \
    godot.field = (GDExtensionInterface##Type)resolve(#field); \
    if (!godot.field) return 0;
    LOAD(string_name_new_with_latin1_chars, StringNameNewWithLatin1Chars)
    LOAD(string_new_with_utf8_chars, StringNewWithUtf8Chars)
    LOAD(variant_get_ptr_operator_evaluator, VariantGetPtrOperatorEvaluator)
    LOAD(variant_get_ptr_destructor, VariantGetPtrDestructor)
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
    LOAD(variant_get_type, VariantGetType)
#undef LOAD
    if (!ikemen_music_resolve(resolve, class_library)) return 0;
    library = class_library;
    *out = (GDExtensionInitialization){GDEXTENSION_INITIALIZATION_SCENE, NULL, initialize, terminate};
    return 1;
}
