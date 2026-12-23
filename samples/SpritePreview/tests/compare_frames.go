// Compare decoded pixels of the real Go renderer and the Godot viewport.
package main

import (
	"fmt"
	"image"
	"image/color"
	"image/png"
	"os"
	"path/filepath"
)

func read(name string) (image.Image, error) {
	f, err := os.Open(name)
	if err != nil {
		return nil, err
	}
	defer f.Close()
	return png.Decode(f)
}

func compare(a, b image.Image, marker bool) (int, int, error) {
	bounds := a.Bounds()
	if bounds != b.Bounds() || bounds.Dx() != 320 || bounds.Dy() != 240 {
		return 0, 0, fmt.Errorf("unexpected canvas %v vs %v", bounds, b.Bounds())
	}
	ink := 0
	for y := 0; y < bounds.Dy(); y++ {
		for x := 0; x < bounds.Dx(); x++ {
			original := color.NRGBAModel.Convert(a.At(x, y)).(color.NRGBA)
			port := color.NRGBAModel.Convert(b.At(x, y)).(color.NRGBA)
			if original != port {
				return x, y, fmt.Errorf("Go %v; Godot %v", original, port)
			}
			if original != (color.NRGBA{20, 28, 36, 255}) {
				ink++
			}
		}
	}
	if (marker && ink != 6) || (!marker && ink < 100) {
		return 0, 0, fmt.Errorf("unexpected visibility, saw %d ink pixels", ink)
	}
	return 0, 0, nil
}

func main() {
	if len(os.Args) != 3 {
		fmt.Fprintln(os.Stderr, "compare_frames GO_PNG_DIRECTORY GODOT_PNG_DIRECTORY")
		os.Exit(2)
	}
	cases := []string{"trainingdummy.png"}
	for _, palette := range []int{1, 2} {
		for _, tick := range []int{0, 2, 4, 6} {
			cases = append(cases, fmt.Sprintf("p%d-t%d.png", palette, tick))
		}
	}
	for _, name := range cases {
		a, err := read(filepath.Join(os.Args[1], name))
		if err != nil {
			fmt.Fprintln(os.Stderr, err)
			os.Exit(1)
		}
		b, err := read(filepath.Join(os.Args[2], name))
		if err != nil {
			fmt.Fprintln(os.Stderr, err)
			os.Exit(1)
		}
		if x, y, err := compare(a, b, name != "trainingdummy.png"); err != nil {
			fmt.Fprintf(os.Stderr, "%s first difference at (%d,%d): %v\n", name, x, y, err)
			os.Exit(1)
		}
		fmt.Printf("%s 320×240 RGBA exact\n", name)
	}
}
