#ifndef IKEMEN_MUSIC_STREAM_H
#define IKEMEN_MUSIC_STREAM_H

#include "gdextension_interface.h"

GDExtensionBool ikemen_music_resolve(GDExtensionInterfaceGetProcAddress resolve, GDExtensionClassLibraryPtr library);
void ikemen_music_register(void);
void ikemen_music_unregister(void);

#endif
