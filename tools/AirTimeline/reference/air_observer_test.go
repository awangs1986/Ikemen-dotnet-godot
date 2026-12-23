package main

import (
	"encoding/json"
	"os"
	"testing"
)

// This test is compiled in a temporary copy of the unmodified upstream package.
// It supplies an AIR asset; all parsing, timing and collision selection are upstream's.
type airView struct {
	Element     int32        `json:"element"`
	ElementTime int32        `json:"elementTime"`
	Time        int32        `json:"time"`
	AnimTime    int32        `json:"animTime"`
	LoopEnd     bool         `json:"loopEnd"`
	Group       int32        `json:"group"`
	Number      int32        `json:"number"`
	OffsetX     int32        `json:"offsetX"`
	OffsetY     int32        `json:"offsetY"`
	Duration    int32        `json:"duration"`
	FlipX       bool         `json:"flipX"`
	FlipY       bool         `json:"flipY"`
	Attack      [][4]float32 `json:"attack"`
	Hurt        [][4]float32 `json:"hurt"`
}

func observeAir(c *Char, frame *AnimFrame, index int32) airView {
	a := c.anim
	return airView{index, a.curelemtime, a.curtime, a.AnimTime(), a.loopend,
		frame.Group, frame.Number, frame.Xoffset, frame.Yoffset, frame.Time,
		frame.Hscale < 0, frame.Vscale < 0, c.getClsn(1), c.getClsn(2)}
}

func TestAirTimelineObservation(t *testing.T) {
	filename := os.Getenv("IKEMEN_AIR_INPUT")
	text, err := LoadText(filename)
	if err != nil {
		t.Fatal(err)
	}
	lines, index := SplitAndTrim(text, "\n"), 0
	table := ReadAnimationTable(filename, nil, nil, lines, &index, false)
	output, err := os.Create(os.Getenv("IKEMEN_AIR_OUTPUT"))
	if err != nil {
		t.Fatal(err)
	}
	defer output.Close()
	writer := json.NewEncoder(output)
	for _, tc := range []struct{ id, count int32 }{{701, 19}, {702, 8}, {703, 9}, {704, 4}} {
		c := Char{anim: table.get(tc.id)}
		if c.anim == nil {
			t.Fatalf("absent AIR action %d", tc.id)
		}
		for i := int32(0); i < tc.count; i++ {
			c.minus = 0
			state := observeAir(&c, c.anim.CurrentFrame(), c.anim.curelem)
			// Char.update prepares the displayed sprite on ordinary active ticks.
			c.anim.UpdateSprite()
			// Char.tick caches the frame for collision and rendering, then advances Action.
			c.updateCurFrame()
			c.minus = 3
			display := observeAir(&c, c.anim.drawFrame(), c.anim.drawidx)
			c.anim.Action()
			c.minus = 0
			next := observeAir(&c, c.anim.CurrentFrame(), c.anim.curelem)
			row := struct {
				Action  int32   `json:"action"`
				Tick    int32   `json:"tick"`
				State   airView `json:"state"`
				Display airView `json:"display"`
				Next    airView `json:"next"`
			}{tc.id, i, state, display, next}
			if err := writer.Encode(row); err != nil {
				t.Fatal(err)
			}
		}
	}
}
