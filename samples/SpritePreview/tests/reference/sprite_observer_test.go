package main

import (
	"crypto/sha256"
	"encoding/json"
	"fmt"
	"os"
	"sort"
	"testing"
)

// Observe the exact bytes passed to the GPU by the original loadSff.
// Drawing is checked separately by running the original OpenGL renderer.
type spriteSink struct{ Renderer }
type textureBytes struct {
	Texture
	data []byte
}

func (spriteSink) newTexture(w, h, depth int32, filter bool) Texture { return &textureBytes{} }
func (t *textureBytes) SetData(b []byte)                             { t.data = append([]byte(nil), b...) }

type spriteObservation struct {
	Group, Number, Width, Height, AxisX, AxisY, Palette int
	Indices, Rgba                                       string
}

func TestSpritePixels(t *testing.T) {
	gfx = spriteSink{}
	var inputs map[string]string
	if err := json.Unmarshal([]byte(os.Getenv("SPRITE_INPUTS")), &inputs); err != nil {
		t.Fatal(err)
	}
	records := make(map[string][]spriteObservation)
	for name, file := range inputs {
		archive, err := loadSff(file, true, true, false)
		if err != nil {
			t.Fatal(err)
		}
		var list []spriteObservation
		for _, sprite := range archive.sprites {
			pixels := sprite.Tex.(*textureBytes).data
			palette := sprite.GetPal(&archive.palList)
			rgba := make([]byte, len(pixels)*4)
			for i, color := range pixels {
				if color == 0 {
					continue
				}
				value := palette[int(color)]
				for channel := 0; channel < 4; channel++ {
					rgba[4*i+channel] = byte(value >> (8 * channel))
				}
			}
			list = append(list, spriteObservation{int(sprite.Group), int(sprite.Number), int(sprite.Size[0]), int(sprite.Size[1]),
				int(sprite.Offset[0]), int(sprite.Offset[1]), sprite.palidx, fmt.Sprintf("%x", sha256.Sum256(pixels)), fmt.Sprintf("%x", sha256.Sum256(rgba))})
		}
		sort.Slice(list, func(i, j int) bool {
			if list[i].Group != list[j].Group {
				return list[i].Group < list[j].Group
			}
			return list[i].Number < list[j].Number
		})
		records[name] = list
	}
	out, err := os.Create(os.Getenv("SPRITE_OUTPUT"))
	if err != nil {
		t.Fatal(err)
	}
	defer out.Close()
	if err := json.NewEncoder(out).Encode(records); err != nil {
		t.Fatal(err)
	}
}
