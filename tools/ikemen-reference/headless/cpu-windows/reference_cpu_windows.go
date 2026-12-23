//go:build windows && amd64 && observer_cpu

package main

/*
#include <SDL2/SDL_keycode.h>
#include <SDL2/SDL_gamecontroller.h>
*/
import "C"

import (
	"fmt"
	"io"
	"os"
	"sync"
	"time"

	mgl "github.com/go-gl/mathgl/mgl32"
	"github.com/golang/freetype/truetype"
	"github.com/gopxl/beep/v2"
	lua "github.com/yuin/gopher-lua"
	"golang.org/x/image/font"
)

// Input values come from the locked SDL2 headers at build time. This file has
// no SDL calls or link flags. The named types match the pinned Go SDL binding.

type cpuKeycode C.SDL_Keycode

const (
	cpuSDL_K_0            = C.SDLK_0
	cpuSDL_K_1            = C.SDLK_1
	cpuSDL_K_2            = C.SDLK_2
	cpuSDL_K_3            = C.SDLK_3
	cpuSDL_K_4            = C.SDLK_4
	cpuSDL_K_5            = C.SDLK_5
	cpuSDL_K_6            = C.SDLK_6
	cpuSDL_K_7            = C.SDLK_7
	cpuSDL_K_8            = C.SDLK_8
	cpuSDL_K_9            = C.SDLK_9
	cpuSDL_K_BACKQUOTE    = C.SDLK_BACKQUOTE
	cpuSDL_K_BACKSLASH    = C.SDLK_BACKSLASH
	cpuSDL_K_BACKSPACE    = C.SDLK_BACKSPACE
	cpuSDL_K_CAPSLOCK     = C.SDLK_CAPSLOCK
	cpuSDL_K_COMMA        = C.SDLK_COMMA
	cpuSDL_K_DELETE       = C.SDLK_DELETE
	cpuSDL_K_DOWN         = C.SDLK_DOWN
	cpuSDL_K_END          = C.SDLK_END
	cpuSDL_K_EQUALS       = C.SDLK_EQUALS
	cpuSDL_K_ESCAPE       = C.SDLK_ESCAPE
	cpuSDL_K_F1           = C.SDLK_F1
	cpuSDL_K_F10          = C.SDLK_F10
	cpuSDL_K_F11          = C.SDLK_F11
	cpuSDL_K_F12          = C.SDLK_F12
	cpuSDL_K_F13          = C.SDLK_F13
	cpuSDL_K_F14          = C.SDLK_F14
	cpuSDL_K_F15          = C.SDLK_F15
	cpuSDL_K_F16          = C.SDLK_F16
	cpuSDL_K_F17          = C.SDLK_F17
	cpuSDL_K_F18          = C.SDLK_F18
	cpuSDL_K_F19          = C.SDLK_F19
	cpuSDL_K_F2           = C.SDLK_F2
	cpuSDL_K_F20          = C.SDLK_F20
	cpuSDL_K_F21          = C.SDLK_F21
	cpuSDL_K_F22          = C.SDLK_F22
	cpuSDL_K_F23          = C.SDLK_F23
	cpuSDL_K_F24          = C.SDLK_F24
	cpuSDL_K_F3           = C.SDLK_F3
	cpuSDL_K_F4           = C.SDLK_F4
	cpuSDL_K_F5           = C.SDLK_F5
	cpuSDL_K_F6           = C.SDLK_F6
	cpuSDL_K_F7           = C.SDLK_F7
	cpuSDL_K_F8           = C.SDLK_F8
	cpuSDL_K_F9           = C.SDLK_F9
	cpuSDL_K_HOME         = C.SDLK_HOME
	cpuSDL_K_INSERT       = C.SDLK_INSERT
	cpuSDL_K_KP_0         = C.SDLK_KP_0
	cpuSDL_K_KP_1         = C.SDLK_KP_1
	cpuSDL_K_KP_2         = C.SDLK_KP_2
	cpuSDL_K_KP_3         = C.SDLK_KP_3
	cpuSDL_K_KP_4         = C.SDLK_KP_4
	cpuSDL_K_KP_5         = C.SDLK_KP_5
	cpuSDL_K_KP_6         = C.SDLK_KP_6
	cpuSDL_K_KP_7         = C.SDLK_KP_7
	cpuSDL_K_KP_8         = C.SDLK_KP_8
	cpuSDL_K_KP_9         = C.SDLK_KP_9
	cpuSDL_K_KP_DIVIDE    = C.SDLK_KP_DIVIDE
	cpuSDL_K_KP_ENTER     = C.SDLK_KP_ENTER
	cpuSDL_K_KP_EQUALS    = C.SDLK_KP_EQUALS
	cpuSDL_K_KP_MINUS     = C.SDLK_KP_MINUS
	cpuSDL_K_KP_MULTIPLY  = C.SDLK_KP_MULTIPLY
	cpuSDL_K_KP_PERIOD    = C.SDLK_KP_PERIOD
	cpuSDL_K_KP_PLUS      = C.SDLK_KP_PLUS
	cpuSDL_K_LALT         = C.SDLK_LALT
	cpuSDL_K_LCTRL        = C.SDLK_LCTRL
	cpuSDL_K_LEFT         = C.SDLK_LEFT
	cpuSDL_K_LEFTBRACKET  = C.SDLK_LEFTBRACKET
	cpuSDL_K_LGUI         = C.SDLK_LGUI
	cpuSDL_K_LSHIFT       = C.SDLK_LSHIFT
	cpuSDL_K_MENU         = C.SDLK_MENU
	cpuSDL_K_MINUS        = C.SDLK_MINUS
	cpuSDL_K_NUMLOCKCLEAR = C.SDLK_NUMLOCKCLEAR
	cpuSDL_K_PAGEDOWN     = C.SDLK_PAGEDOWN
	cpuSDL_K_PAGEUP       = C.SDLK_PAGEUP
	cpuSDL_K_PAUSE        = C.SDLK_PAUSE
	cpuSDL_K_PERIOD       = C.SDLK_PERIOD
	cpuSDL_K_PRINTSCREEN  = C.SDLK_PRINTSCREEN
	cpuSDL_K_QUOTE        = C.SDLK_QUOTE
	cpuSDL_K_RALT         = C.SDLK_RALT
	cpuSDL_K_RCTRL        = C.SDLK_RCTRL
	cpuSDL_K_RETURN       = C.SDLK_RETURN
	cpuSDL_K_RGUI         = C.SDLK_RGUI
	cpuSDL_K_RIGHT        = C.SDLK_RIGHT
	cpuSDL_K_RIGHTBRACKET = C.SDLK_RIGHTBRACKET
	cpuSDL_K_RSHIFT       = C.SDLK_RSHIFT
	cpuSDL_K_SCROLLLOCK   = C.SDLK_SCROLLLOCK
	cpuSDL_K_SEMICOLON    = C.SDLK_SEMICOLON
	cpuSDL_K_SLASH        = C.SDLK_SLASH
	cpuSDL_K_SPACE        = C.SDLK_SPACE
	cpuSDL_K_TAB          = C.SDLK_TAB
	cpuSDL_K_UNKNOWN      = C.SDLK_UNKNOWN
	cpuSDL_K_UP           = C.SDLK_UP
	cpuSDL_K_a            = C.SDLK_a
	cpuSDL_K_b            = C.SDLK_b
	cpuSDL_K_c            = C.SDLK_c
	cpuSDL_K_d            = C.SDLK_d
	cpuSDL_K_e            = C.SDLK_e
	cpuSDL_K_f            = C.SDLK_f
	cpuSDL_K_g            = C.SDLK_g
	cpuSDL_K_h            = C.SDLK_h
	cpuSDL_K_i            = C.SDLK_i
	cpuSDL_K_j            = C.SDLK_j
	cpuSDL_K_k            = C.SDLK_k
	cpuSDL_K_l            = C.SDLK_l
	cpuSDL_K_m            = C.SDLK_m
	cpuSDL_K_n            = C.SDLK_n
	cpuSDL_K_o            = C.SDLK_o
	cpuSDL_K_p            = C.SDLK_p
	cpuSDL_K_q            = C.SDLK_q
	cpuSDL_K_r            = C.SDLK_r
	cpuSDL_K_s            = C.SDLK_s
	cpuSDL_K_t            = C.SDLK_t
	cpuSDL_K_u            = C.SDLK_u
	cpuSDL_K_v            = C.SDLK_v
	cpuSDL_K_w            = C.SDLK_w
	cpuSDL_K_x            = C.SDLK_x
	cpuSDL_K_y            = C.SDLK_y
	cpuSDL_K_z            = C.SDLK_z
)

type cpuKeymod C.SDL_Keymod

const (
	cpuSDL_KMOD_ALT   = C.KMOD_ALT
	cpuSDL_KMOD_CTRL  = C.KMOD_CTRL
	cpuSDL_KMOD_GUI   = C.KMOD_GUI
	cpuSDL_KMOD_SHIFT = C.KMOD_SHIFT
)

type cpuControllerButton C.SDL_GameControllerButton

const (
	cpuSDL_CONTROLLER_BUTTON_A             = C.SDL_CONTROLLER_BUTTON_A
	cpuSDL_CONTROLLER_BUTTON_B             = C.SDL_CONTROLLER_BUTTON_B
	cpuSDL_CONTROLLER_BUTTON_BACK          = C.SDL_CONTROLLER_BUTTON_BACK
	cpuSDL_CONTROLLER_BUTTON_DPAD_DOWN     = C.SDL_CONTROLLER_BUTTON_DPAD_DOWN
	cpuSDL_CONTROLLER_BUTTON_DPAD_LEFT     = C.SDL_CONTROLLER_BUTTON_DPAD_LEFT
	cpuSDL_CONTROLLER_BUTTON_DPAD_RIGHT    = C.SDL_CONTROLLER_BUTTON_DPAD_RIGHT
	cpuSDL_CONTROLLER_BUTTON_DPAD_UP       = C.SDL_CONTROLLER_BUTTON_DPAD_UP
	cpuSDL_CONTROLLER_BUTTON_GUIDE         = C.SDL_CONTROLLER_BUTTON_GUIDE
	cpuSDL_CONTROLLER_BUTTON_LEFTSHOULDER  = C.SDL_CONTROLLER_BUTTON_LEFTSHOULDER
	cpuSDL_CONTROLLER_BUTTON_LEFTSTICK     = C.SDL_CONTROLLER_BUTTON_LEFTSTICK
	cpuSDL_CONTROLLER_BUTTON_RIGHTSHOULDER = C.SDL_CONTROLLER_BUTTON_RIGHTSHOULDER
	cpuSDL_CONTROLLER_BUTTON_RIGHTSTICK    = C.SDL_CONTROLLER_BUTTON_RIGHTSTICK
	cpuSDL_CONTROLLER_BUTTON_START         = C.SDL_CONTROLLER_BUTTON_START
	cpuSDL_CONTROLLER_BUTTON_X             = C.SDL_CONTROLLER_BUTTON_X
	cpuSDL_CONTROLLER_BUTTON_Y             = C.SDL_CONTROLLER_BUTTON_Y
)

const (
	cpuSDL_CONTROLLER_AXIS_TRIGGERLEFT  = C.SDL_CONTROLLER_AXIS_TRIGGERLEFT
	cpuSDL_CONTROLLER_AXIS_TRIGGERRIGHT = C.SDL_CONTROLLER_AXIS_TRIGGERRIGHT
)

func cpuReject(feature string) {
	// A failed host capability must never be signed as a complete observation.
	headlessAbort("observer_cpu does not support " + feature)
}

func cpuCheckScenario() {
	if referenceHeadless == nil {
		cpuReject("running without a scripted scenario")
	}
	if len(os.Args) != 4 || os.Args[1] != "-nojoy" ||
		os.Args[2] != "-config" || os.Args[3] != "reference/config.ini" {
		cpuReject("arguments other than -nojoy -config reference/config.ini")
	}
	s := referenceHeadless.scenario
	if s.Entry != "game" || s.Delay != nil || s.Rollback != nil ||
		s.ObserveAnalogInput || s.ObserveContinueCredits || s.ObserveWelcomeBoundary ||
		s.Limits["pause"] != 0 {
		cpuReject("scenario outside offline Local VS")
	}
}

func cpuRestrictLua(l *lua.LState) {
	for _, capability := range [][2]string{{"os", "execute"}, {"io", "popen"}, {"package", "loadlib"}} {
		lib, ok := l.GetGlobal(capability[0]).(*lua.LTable)
		if !ok {
			continue
		}
		method := capability[0] + "." + capability[1]
		l.SetField(lib, capability[1], l.NewFunction(func(*lua.LState) int {
			cpuReject(method)
			return 0
		}))
	}
}

func cpuCheckMode(mode string) {
	if mode != "" && mode != "versus" {
		cpuReject("game mode " + mode)
	}
}

type Window struct {
	w, h int
	fullscreen bool
}

func (s *System) newWindow(w, h int) (*Window, error) {
	if s.cfg.Video.WindowWidth > 0 || s.cfg.Video.WindowHeight > 0 {
		w, h = int(s.cfg.Video.WindowWidth), int(s.cfg.Video.WindowHeight)
	}
	if w < 1 || h < 1 {
		return nil, fmt.Errorf("invalid observation viewport %dx%d", w, h)
	}
	return &Window{w: w, h: h}, nil
}

func (w *Window) GetSize() (int, int) { return w.w, w.h }
func (*Window) SwapBuffers() {}
func (*Window) pollEvents() {}
func (*Window) shouldClose() bool { return false }
func (*Window) Close() {}
func (*Window) UpdateDebugFPS() {}
func (*Window) SetSwapInterval(int) {}
func (*Window) toggleFullscreen() { cpuReject("changing fullscreen") }
func (*Window) GetClipboardString() string {
	cpuReject("reading the system clipboard")
	return ""
}

func NewLogWriter() io.Writer { return os.Stderr }
func Logcat(message string) { fmt.Println(message) }
func ShowErrorDialog(message string) { fmt.Fprintln(os.Stderr, message) }
func ShowInfoDialog(message, title string) { fmt.Fprintln(os.Stderr, title, message) }

type cpuTexture struct {
	width, height int32
}

var _ Texture = (*cpuTexture)(nil)

func (t *cpuTexture) IsValid() bool { return t != nil && t.width > 0 && t.height > 0 }
func (t *cpuTexture) GetWidth() int32 { return t.width }
func (t *cpuTexture) GetHeight() int32 { return t.height }
func (*cpuTexture) SetData([]byte) {}
func (*cpuTexture) SetSubData([]byte, int32, int32, int32, int32, int32) {}
func (*cpuTexture) SetDataG([]byte, TextureSamplingParam, TextureSamplingParam, TextureSamplingParam, TextureSamplingParam) {}
func (*cpuTexture) SetPixelData([]float32) { cpuReject("floating-point textures") }
// The pinned GL33 backend has no CopyData implementation.
func (*cpuTexture) CopyData(*Texture) {}

type cpuRenderer struct{}

var _ Renderer = (*cpuRenderer)(nil)

func (*cpuRenderer) GetName() string { return "Observer CPU" }
func (*cpuRenderer) DebugInfo() string { return "CPU observation; framebuffer unavailable" }
func (*cpuRenderer) Init() {}
func (*cpuRenderer) Close() {}
func (*cpuRenderer) BeginFrame(bool) {}
func (*cpuRenderer) EndFrame() {}
func (*cpuRenderer) Await() {}
func (*cpuRenderer) IsModelEnabled() bool { return false }
func (*cpuRenderer) IsShadowEnabled() bool { return false }
func (r *cpuRenderer) newTexture(width, height, depth int32, _ bool) Texture {
	switch depth {
	case 8, 24, 32:
		return &cpuTexture{width: width, height: height}
	default:
		cpuReject(fmt.Sprintf("texture depth %d", depth))
		return nil
	}
}
func (r *cpuRenderer) newPaletteTexture() Texture { return r.newTexture(256, 1, 32, false) }
func (*cpuRenderer) NeedsGrabPass() bool { return false }
func (*cpuRenderer) SetSpritePipeline(shader string) {
	if shader != "" {
		cpuReject("custom sprite pipeline " + shader)
	}
}
func (*cpuRenderer) OrthographicProjectionMatrix(left, right, bottom, top, near, far float32) mgl.Mat4 {
	return mgl.Ortho(left, right, bottom, top, near, far)
}
func (*cpuRenderer) PerspectiveProjectionMatrix(angle, aspect, near, far float32) mgl.Mat4 {
	return mgl.Perspective(angle, aspect, near, far)
}
func (*cpuRenderer) NewWorkerThread() bool { return false }

// The subset used by the stock two-dimensional sprite/UI path has no pixel output.
func (*cpuRenderer) EnableBlending(BlendEquation, BlendFunc, BlendFunc) {}
func (*cpuRenderer) DisableBlending() {}
func (*cpuRenderer) EnableScissor(int32, int32, int32, int32) {}
func (*cpuRenderer) DisableScissor() {}
func (*cpuRenderer) SetUniformI(string, int) {}
func (*cpuRenderer) SetUniformF(string, ...float32) {}
func (*cpuRenderer) SetUniformFv(string, []float32) {}
func (*cpuRenderer) SetUniformMatrix(string, []float32) {}
func (*cpuRenderer) SetTexture(string, Texture) {}
func (*cpuRenderer) SetVertexData(...float32) {}
func (*cpuRenderer) RenderQuad() {}
func (*cpuRenderer) SetVSync(int) {}
func (*cpuRenderer) LoadCustomSpriteShader(shaderName string, shaderData []byte) uint32 { cpuReject("LoadCustomSpriteShader"); return 0 }
func (*cpuRenderer) UnloadCustomSpriteShader(shaderName string) { cpuReject("UnloadCustomSpriteShader") }
func (*cpuRenderer) SetCustomUniforms(params [16]float32) { cpuReject("SetCustomUniforms") }
func (*cpuRenderer) ResolveBackBuffer() Texture { cpuReject("ResolveBackBuffer"); return nil }
func (*cpuRenderer) prepareShadowMapPipeline(bufferIndex uint32) { cpuReject("prepareShadowMapPipeline") }
func (*cpuRenderer) setShadowMapPipeline(doubleSided, invertFrontFace, useUV, useNormal, useTangent, useVertColor, useJoint0, useJoint1 bool, numVertices, vertAttrOffset uint32) { cpuReject("setShadowMapPipeline") }
func (*cpuRenderer) ReleaseShadowPipeline() { cpuReject("ReleaseShadowPipeline") }
func (*cpuRenderer) prepareModelPipeline(bufferIndex uint32, env *Environment) { cpuReject("prepareModelPipeline") }
func (*cpuRenderer) SetModelPipeline(eq BlendEquation, src, dst BlendFunc, depthTest, depthMask, doubleSided, invertFrontFace, useUV, useNormal, useTangent, useVertColor, useJoint0, useJoint1, useOutlineAttribute bool, numVertices, vertAttrOffset uint32) { cpuReject("SetModelPipeline") }
func (*cpuRenderer) SetMeshOutlinePipeline(invertFrontFace bool, meshOutline float32) { cpuReject("SetMeshOutlinePipeline") }
func (*cpuRenderer) ReleaseModelPipeline() { cpuReject("ReleaseModelPipeline") }
func (*cpuRenderer) newModelTexture(width, height, depth int32, filter bool) (t Texture) { cpuReject("newModelTexture"); return nil }
func (*cpuRenderer) newDataTexture(width, height int32) (t Texture) { cpuReject("newDataTexture"); return nil }
func (*cpuRenderer) newHDRTexture(width, height int32) (t Texture) { cpuReject("newHDRTexture"); return nil }
func (*cpuRenderer) newCubeMapTexture(widthHeight int32, mipmap bool, lowestMipLevel int32) (t Texture) { cpuReject("newCubeMapTexture"); return nil }
func (*cpuRenderer) ReadPixels(data []uint8, width, height int) { cpuReject("ReadPixels") }
func (*cpuRenderer) SetModelUniformI(name string, val int) { cpuReject("SetModelUniformI") }
func (*cpuRenderer) SetModelUniformF(name string, values ...float32) { cpuReject("SetModelUniformF") }
func (*cpuRenderer) SetModelUniformFv(name string, values []float32) { cpuReject("SetModelUniformFv") }
func (*cpuRenderer) SetModelUniformMatrix(name string, value []float32) { cpuReject("SetModelUniformMatrix") }
func (*cpuRenderer) SetModelUniformMatrix3(name string, value []float32) { cpuReject("SetModelUniformMatrix3") }
func (*cpuRenderer) SetModelTexture(name string, t Texture) { cpuReject("SetModelTexture") }
func (*cpuRenderer) SetShadowMapUniformI(name string, val int) { cpuReject("SetShadowMapUniformI") }
func (*cpuRenderer) SetShadowMapUniformF(name string, values ...float32) { cpuReject("SetShadowMapUniformF") }
func (*cpuRenderer) SetShadowMapUniformFv(name string, values []float32) { cpuReject("SetShadowMapUniformFv") }
func (*cpuRenderer) SetShadowMapUniformMatrix(name string, value []float32) { cpuReject("SetShadowMapUniformMatrix") }
func (*cpuRenderer) SetShadowMapUniformMatrix3(name string, value []float32) { cpuReject("SetShadowMapUniformMatrix3") }
func (*cpuRenderer) SetShadowMapTexture(name string, t Texture) { cpuReject("SetShadowMapTexture") }
func (*cpuRenderer) SetShadowFrameTexture(i uint32) { cpuReject("SetShadowFrameTexture") }
func (*cpuRenderer) SetShadowFrameCubeTexture(i uint32) { cpuReject("SetShadowFrameCubeTexture") }
func (*cpuRenderer) SetModelVertexData(bufferIndex uint32, values []byte) { cpuReject("SetModelVertexData") }
func (*cpuRenderer) SetModelIndexData(bufferIndex uint32, values ...uint32) { cpuReject("SetModelIndexData") }
func (*cpuRenderer) RenderElements(mode PrimitiveMode, count, offset int) { cpuReject("RenderElements") }
func (*cpuRenderer) RenderShadowMapElements(mode PrimitiveMode, count, offset int) { cpuReject("RenderShadowMapElements") }
func (*cpuRenderer) RenderCubeMap(envTexture Texture, cubeTexture Texture) { cpuReject("RenderCubeMap") }
func (*cpuRenderer) RenderFilteredCubeMap(distribution int32, cubeTexture Texture, filteredTexture Texture, mipmapLevel, sampleCount int32, roughness float32) { cpuReject("RenderFilteredCubeMap") }
func (*cpuRenderer) RenderLUT(distribution int32, cubeTexture Texture, lutTexture Texture, sampleCount int32) { cpuReject("RenderLUT") }

type cpuFontRenderer struct{}

var _ FontRenderer = (*cpuFontRenderer)(nil)
var _ Font = (*cpuFont)(nil)

func (*cpuFontRenderer) Init(interface{}) {}

func (*cpuFontRenderer) LoadFont(path string, scale int32, _, _ int) (interface{}, error) {
	raw, err := os.ReadFile(path)
	if err != nil {
		return nil, err
	}
	ttf, err := truetype.Parse(raw)
	if err != nil {
		return nil, err
	}
	return &cpuFont{face: truetype.NewFace(ttf, &truetype.Options{
		Size: float64(scale), DPI: 72, Hinting: font.HintingFull,
	})}, nil
}

type cpuFont struct {
	face font.Face
}

func (*cpuFont) SetColor(float32, float32, float32, float32) {}
func (*cpuFont) SetPalFX(ShaderPalFX) {}
func (*cpuFont) UpdateResolution(int, int) {}
func (f *cpuFont) Width(scale, spacing float32, format string, args ...interface{}) float32 {
	var width float32
	for i, runeValue := range []rune(fmt.Sprintf(format, args...)) {
		_, advance, ok := f.face.GlyphBounds(runeValue)
		if !ok {
			advance, _ = f.face.GlyphAdvance(runeValue)
		}
		if i > 0 {
			width += spacing * scale
		}
		width += float32(advance>>6) * scale
	}
	return width
}
func (f *cpuFont) Printf(_, _, xscl, _, spacing float32, _ int32, _ bool, _ [4]int32,
	_ float32, _ Rotation, _ int32, _, _, _ float32, format string, args ...interface{}) error {
	f.Width(xscl, spacing, format, args...)
	return nil
}

func LoadFntTtf(f *Fnt, fontfile, filename string, height int32) {
	path := SearchFile(filename, []string{fontfile, sys.motif.Def, "", "data/"}, "font/")
	if FileExist(path) == "" {
		cpuReject("system font lookup for " + filename)
	}
	if height == -1 {
		height = int32(f.Size[1])
	} else {
		f.Size[1] = uint16(height)
	}
	ttf, err := gfxFont.LoadFont(path, height, int(sys.gameWidth), int(sys.gameHeight))
	if err != nil {
		panic(fmt.Errorf("unsupported bundled TrueType font %q: %w", filename, err))
	}
	f.ttf = ttf.(Font)
	f.palettes = make([][256]uint32, 1)
}

type AudioSink interface {
	Init(beep.SampleRate, int) error
	Play(beep.Streamer)
	Lock()
	Unlock()
	Close()
	FillAudio()
}

var speaker AudioSink

type cpuSpeaker struct {
	mu sync.Mutex
	mixer beep.Mixer
	samples [][2]float64
	rate beep.SampleRate
	last time.Time
	deadline time.Time
	stop chan struct{}
	done chan struct{}
}

var _ AudioSink = (*cpuSpeaker)(nil)

func (s *cpuSpeaker) Init(rate beep.SampleRate, bufferSize int) error {
	if rate <= 0 || bufferSize <= 0 {
		return fmt.Errorf("invalid audio stream rate or buffer")
	}
	s.rate, s.samples = rate, make([][2]float64, bufferSize)
	s.stop, s.done = make(chan struct{}), make(chan struct{})
	s.last = time.Now()
	s.deadline = s.last
	go func() {
		defer close(s.done)
		ticker := time.NewTicker(17 * time.Millisecond)
		defer ticker.Stop()
		for {
			select {
			case <-s.stop:
				return
			case <-ticker.C:
				s.FillAudio()
			}
		}
	}()
	return nil
}

func (s *cpuSpeaker) FillAudio() {
	s.mu.Lock()
	defer s.mu.Unlock()
	now := time.Now()
	chunk := time.Duration(len(s.samples)) * time.Second / time.Duration(s.rate)
	// Approximate the historical SDL dummy queue's one-chunk high-water mark.
	// Keep decoders and streams advancing, without emitting or logging PCM.
	if s.deadline.Sub(now) > chunk {
		return
	}
	if s.deadline.Before(now) {
		s.deadline = now
	}
	n, _ := s.mixer.Stream(s.samples)
	s.deadline = s.deadline.Add(time.Duration(n) * time.Second / time.Duration(s.rate))
}

func (s *cpuSpeaker) Play(stream beep.Streamer) {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.mixer.Add(stream)
}
func (s *cpuSpeaker) Lock() { s.mu.Lock() }
func (s *cpuSpeaker) Unlock() { s.mu.Unlock() }
func (s *cpuSpeaker) Close() {
	if s.stop != nil {
		close(s.stop)
		<-s.done
		s.stop = nil
	}
}
