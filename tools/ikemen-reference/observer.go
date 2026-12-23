package main

// This observation shim is compiled only into the reference executable.
// Kick a capture off before Lua loads the fixture. Supply physical input to the
// upstream replay reader and take a snapshot after System.action finishes.
import (
	"encoding/json"
	"fmt"
	"os"
)

type captureInput struct {
	Schema    int          `json:"schema"`
	Seed      int32        `json:"seed"`
	Inputs    [][2]int16   `json:"inputs"`
	Analog    [][2][6]int8 `json:"analog"`
	Clipboard bool         `json:"capture_clipboard"`
}

type capturePlayer struct {
	State          int32      `json:"state"`
	StateTime      int32      `json:"state_time"`
	Action         int32      `json:"action"`
	AirElement     int32      `json:"air_element"`
	AirElementTime int32      `json:"air_element_time"`
	DrawElement    int32      `json:"draw_element"`
	Position       [3]float32 `json:"position"`
	Facing         float32    `json:"facing"`
	Life           int32      `json:"life"`
	HitPauseTime   int32      `json:"hit_pause_time"`
}

type captureFrame struct {
	Frame      int              `json:"frame"`
	Tick       int              `json:"tick"`
	RoundState int32            `json:"round_state"`
	Time       int32            `json:"time"`
	RngState   int32            `json:"rng_state"`
	Input      [2]int16         `json:"input"`
	Players    [2]capturePlayer `json:"players"`
}

type referenceObserver struct {
	tape      captureInput
	replay    ReplayFile
	active    bool
	rows      []captureFrame
	clipboard [][2][]string
	out       string
}

var observer *referenceObserver

func observerInit() {
	tapePath := os.Getenv("IKEMEN_REFERENCE_INPUT")
	tracePath := os.Getenv("IKEMEN_REFERENCE_OUTPUT")
	if tapePath == "" && tracePath == "" {
		return
	}
	if tapePath == "" || tracePath == "" {
		panic("reference capture requires both the input and output paths")
	}
	raw, err := os.ReadFile(tapePath)
	if err != nil {
		panic(err)
	}
	var tape captureInput
	if err := json.Unmarshal(raw, &tape); err != nil {
		panic(err)
	}
	if tape.Schema != 1 || tape.Seed <= 0 || tape.Seed >= IMax || len(tape.Inputs) == 0 {
		panic("invalid reference input tape")
	}
	if len(tape.Analog) != 0 && len(tape.Analog) != len(tape.Inputs) {
		panic("invalid reference analog input tape size")
	}
	for _, pair := range tape.Inputs {
		for _, bits := range pair {
			if bits < 0 || bits > 0x3fff {
				panic("invalid reference input bits")
			}
		}
	}
	Srand(tape.Seed)
	observer = &referenceObserver{tape: tape, out: tracePath}
}

func observerStartTick(s *System) {
	if observer == nil || len(observer.rows) == len(observer.tape.Inputs) || s.roundState() != 2 {
		return
	}
	frame := len(observer.rows)
	if frame > 0 && s.tickCount != observer.rows[frame-1].Tick+1 {
		panic(fmt.Sprintf("reference capture got non-consecutive engine tick %d", s.tickCount))
	}
	for player, bits := range observer.tape.Inputs[frame] {
		observer.replay.ibit[player] = InputBits(bits)
		if len(observer.tape.Analog) > 0 {
			observer.replay.iaxes[player] = observer.tape.Analog[frame][player]
		}
	}
	observer.active = true
}

func observerReplayInput(current *ReplayFile) *ReplayFile {
	if current == nil && observer != nil {
		// Hold neutral while the real match runs its intro.
		return &observer.replay
	}
	return current
}

func (s *System) observerEndTick() {
	if observer == nil || !observer.active {
		return
	}
	observer.active = false
	rows := observer.rows
	frame := captureFrame{
		Frame: len(rows), Tick: s.tickCount, RoundState: s.roundState(), Time: s.curRoundTime,
		RngState: s.randseed,
	}
	var clipboard [2][]string
	for player := 0; player < len(frame.Players); player++ {
		raw := observer.replay.readReplayInput(player)
		var input InputBits
		input.KeysToBits(raw)
		frame.Input[player] = int16(input)
		c := s.chars[player][0]
		if observer.tape.Clipboard {
			clipboard[player] = append([]string(nil), c.clipboardText...)
		}
		frame.Players[player] = capturePlayer{
			State: c.ss.no, StateTime: c.ss.time, Action: c.animNo,
			AirElement: c.anim.curelem, AirElementTime: c.anim.curelemtime,
			DrawElement: c.anim.drawidx, Position: c.pos, Facing: c.facing,
			Life: c.life, HitPauseTime: c.hitPauseTime,
		}
	}
	observer.rows = append(rows, frame)
	if observer.tape.Clipboard {
		observer.clipboard = append(observer.clipboard, clipboard)
	}
	if len(observer.rows) == len(observer.tape.Inputs) {
		report := struct {
			Schema    int            `json:"schema"`
			Seed      int32          `json:"seed"`
			Frames    []captureFrame `json:"frames"`
			Clipboard [][2][]string  `json:"debug_clipboard,omitempty"`
		}{Schema: 1, Seed: observer.tape.Seed, Frames: observer.rows, Clipboard: observer.clipboard}
		f, err := os.Create(observer.out)
		if err != nil {
			panic(err)
		}
		if err := json.NewEncoder(f).Encode(report); err != nil {
			f.Close()
			panic(err)
		}
		if err := f.Close(); err != nil {
			panic(err)
		}
		s.endMatch = true
	}
}
