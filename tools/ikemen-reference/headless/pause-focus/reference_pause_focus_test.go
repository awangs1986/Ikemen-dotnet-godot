package main

import (
	"testing"

	lua "github.com/yuin/gopher-lua"
)

func TestPauseInputSamplesActiveMenuOnHandoff(t *testing.T) {
	l := lua.NewState()
	defer l.Close()
	if err := l.DoString(`
		local parent = {item = 2, items = {{itemname = 'root-first'}, {itemname = 'root-focus'}}}
		local child = {item = 1, items = {{itemname = 'child-first'}, {itemname = 'child-focus'}}}
		parent.loop = function() end
		child.loop = function() end
		parent.submenu = {nested = child}
		menu = {root = parent, currentMenuId = 'root', currentMenu = {parent.loop, parent.loop}, _lastMenuTbl = parent}
		function enterChild()
			menu.currentMenu[1] = child.loop
		end
		function returnToRoot()
			menu._lastMenuTbl = child
			child.item = 2
			menu.currentMenu[1] = menu.currentMenu[2]
		end
	`); err != nil {
		t.Fatal(err)
	}
	s := &System{luaLState: l}
	s.motif.me = MotifMenu{active: true, state: ME_Open}
	h := &headlessObserver{
		scenario: headlessScenario{Limits: map[string]int{"pause": 3}},
		ticks:    map[string]int{"pause": 0, "battle": 1},
		input: map[string]map[int][2]int16{
			"pause": {1: {8, 0}},
		},
	}
	previous := referenceHeadless
	referenceHeadless = h
	t.Cleanup(func() { referenceHeadless = previous })

	for tick, step := range []struct {
		advance string
		focus   string
		input   [2]int16
	}{
		{focus: "root-focus"},
		{advance: "enterChild()", focus: "child-first", input: [2]int16{8, 0}},
		{advance: "returnToRoot()", focus: "root-focus"},
	} {
		if step.advance != "" {
			if err := l.DoString(step.advance); err != nil {
				t.Fatal(err)
			}
		}
		headlessPauseBegin(s)
		if len(h.trace.Observations) != tick+1 {
			t.Fatalf("tick %d: expected one pause input sample", tick)
		}
		row := h.trace.Observations[tick]
		if row.Domain != "pause" || row.Phase != "input" || row.Tick != tick ||
			row.Values["selected"] != step.focus || row.Values["input"] != step.input {
			t.Fatalf("tick %d: got %+v, want selected %q and input %v", tick, row, step.focus, step.input)
		}
		headlessPauseEnd(s)
	}
}
