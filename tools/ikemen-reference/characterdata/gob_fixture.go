// Independent Go standard-library fixtures for the three stock character save types.
package main

import (
	"encoding/gob"
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
)

func must(err error) {
	if err != nil {
		panic(err)
	}
}
func write(dir, file string, kind int32, data interface{}) {
	f, err := os.Create(filepath.Join(dir, file))
	must(err)
	e := gob.NewEncoder(f)
	must(e.Encode(kind))
	must(e.Encode(data))
	must(f.Close())
}
func read(dir, file string, want int32, data interface{}) {
	f, err := os.Open(filepath.Join(dir, file))
	must(err)
	defer f.Close()
	d := gob.NewDecoder(f)
	var kind int32
	must(d.Decode(&kind))
	if kind != want {
		panic(fmt.Sprintf("%s type = %d, want %d", file, kind, want))
	}
	must(d.Decode(data))
}
func main() {
	dir := os.Args[2]
	switch os.Args[1] {
	case "seed":
		write(dir, "original-map.gob", 0, map[string]float32{"selected": 7, "tag_bonus": 2.5, "untouched": 60})
		write(dir, "original-var.gob", 1, map[int32]int32{3: -71})
		write(dir, "original-fvar.gob", 2, map[int32]float32{3: -0.625})
	case "arity-seed":
		write(dir, "shared-input.gob", 0, map[string]float32{"exact_only": 72, "known_bonus": 29})
	case "arity-read":
		var values map[string]float32
		read(dir, "probe.gob", 0, &values)
		must(json.NewEncoder(os.Stdout).Encode(values))
	case "read":
		var maps map[string]float32
		var redirected map[string]float32
		var vars map[int32]int32
		var fvars map[int32]float32
		read(dir, "candidate-map.gob", 0, &maps)
		read(dir, "candidate-redirect.gob", 0, &redirected)
		read(dir, "candidate-var.gob", 1, &vars)
		read(dir, "candidate-fvar.gob", 2, &fvars)
		must(json.NewEncoder(os.Stdout).Encode(map[string]interface{}{"map": maps, "redirected": redirected, "var": vars, "fvar": fvars}))
	default:
		panic("expected seed, read, arity-seed, or arity-read")
	}
}
