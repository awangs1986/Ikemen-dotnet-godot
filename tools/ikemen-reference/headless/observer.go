package main

// This file is copied into the pinned Ikemen GO tree by prepare.py.
import (
	"encoding/json"
	"fmt"
	"io"
	"os"
	"path/filepath"

	lua "github.com/yuin/gopher-lua"
)

type headlessInput struct {
	Domain  string  `json:"domain"`
	Tick    int     `json:"tick"`
	Players []int16 `json:"players"`
}

type headlessNetworkInput struct {
	Phase   int     `json:"phase"`
	Tick    int     `json:"tick"`
	Players []int16 `json:"players"`
}

type headlessScenario struct {
	Schema                  int                    `json:"schema"`
	ID                      string                 `json:"id"`
	Entry                   string                 `json:"entry"`
	Seed                    int32                  `json:"seed"`
	Input                   []headlessInput        `json:"input"`
	Delay                   []headlessNetworkInput `json:"delay_input"`
	Rollback                []headlessNetworkInput `json:"rollback_input"`
	Limits                  map[string]int         `json:"limits"`
	PreventFrameSkip        bool                   `json:"prevent_frame_skip"`
	ObserveCommand          string                 `json:"observe_command"`
	ObserveAnalogInput      bool                   `json:"observe_analog_input"`
	ObserveHelpers          bool                   `json:"observe_helpers"`
	ObserveDamage           bool                   `json:"observe_damage"`
	ObserveCamera           bool                   `json:"observe_camera"`
	ObserveEnvironmentColor bool                   `json:"observe_environment_color"`
	ObserveSpriteSelection  bool                   `json:"observe_sprite_selection"`
	ObserveMatchLineup      bool                   `json:"observe_match_lineup"`
	ObserveContinueCredits  bool                   `json:"observe_continue_credits"`
	ObserveWelcomeBoundary  bool                   `json:"observe_welcome_boundary"`
	Stop                    *struct {
		Domain string `json:"domain"`
		Event  string `json:"event"`
		Tick   *int   `json:"tick"`
	} `json:"stop"`
}

type headlessRow struct {
	Domain string         `json:"domain"`
	Phase  string         `json:"phase"`
	Tick   int            `json:"tick"`
	Key    string         `json:"key,omitempty"`
	Values map[string]any `json:"values"`
}

type headlessTrace struct {
	Schema       int           `json:"schema"`
	Observations []headlessRow `json:"observations"`
	Events       []headlessRow `json:"events"`
	Completion   string        `json:"completion"`
}

type headlessContact struct {
	Attacker     int    `json:"attacker"`
	Target       int    `json:"target"`
	Guarded      bool   `json:"guarded"`
	Reversed     bool   `json:"reversed"`
	ProjectileID *int32 `json:"projectile_id"`
}

type headlessObjectContact struct {
	headlessContact
	AttackerID int32 `json:"attacker_id"`
	TargetID   int32 `json:"target_id"`
}

type headlessScriptStart struct {
	State             int32    `json:"state"`
	StateTime         int32    `json:"state_time"`
	MoveHit           int32    `json:"move_hit"`
	MoveGuarded       int32    `json:"move_guarded"`
	HitPauseTime      int32    `json:"hit_pause_time"`
	Facing            float32  `json:"facing"`
	Commands          []string `json:"commands"`
	CompletedCommands []string `json:"completed_commands"`
}

type headlessWelcome struct {
	entered      bool
	refreshCount int
	readSource   string
	token        string
	controller   int
	inputTick    int
}

type headlessObserver struct {
	scenario            headlessScenario
	output              string
	ticks               map[string]int
	input               map[string]map[int][2]int16
	delayInput          map[[2]int][2]int16
	rollbackInput       map[[2]int][2]int16
	rollbackChecksums   map[int32]uint32
	rollbackPublished   bool
	delayPeer           *NetConnection
	delayPhase          int
	delayStart          int32
	delaySeed           int32
	delayResolved       int
	trace               headlessTrace
	battleActive        bool
	battleEndPending    bool
	battleMotifDue      bool
	battleStopPending   bool
	battleInput         *[2]int16
	battleAnalog        [2]*[6]int8
	battleReplayOffset  *int64
	replayAnalogSource  *ReplayFile
	replayAnalogOffset  *int64
	partnerInputs       []headlessPartnerInput
	collisionPending    bool
	collisionTick       int
	collisionEngineTick int
	demoRunning         bool
	demoReturning       bool
	demoRanking         bool
	uiActive            bool
	uiGroup             string
	uiMode              string
	uiStage             string
	uiArcadeIntro       bool
	welcome             *headlessWelcome
	pauseSampling       bool
	postmatchStage      string
	postmatchPending    string
	continueUndecided   bool
	continueCredits     int32
	endedMatch          bool
	battleStarted       bool
	matchResult         bool
	stopRequested       bool
	replayEnded         bool
	contacts            *[]headlessContact
	objectContacts      *[]headlessObjectContact
	scriptStart         [2]*headlessScriptStart
	commandCompleted    [2]bool
}

var referenceHeadless *headlessObserver

func headlessInit() {
	scenario, output := os.Getenv("IKEMEN_HEADLESS_SCENARIO"), os.Getenv("IKEMEN_HEADLESS_OUTPUT")
	if scenario == "" && output == "" {
		return
	}
	if scenario == "" || output == "" {
		headlessAbort("reference capture requires scenario and output paths")
	}
	raw, err := os.ReadFile(scenario)
	if err != nil {
		headlessAbort(err.Error())
	}
	h := &headlessObserver{output: output, input: map[string]map[int][2]int16{
		"ui": {}, "battle": {}, "postmatch": {}, "pause": {},
	}, ticks: map[string]int{"ui": 0, "battle": 0, "postmatch": 0, "pause": 0},
		delayPhase: -1, delayResolved: -1,
		trace: headlessTrace{1, []headlessRow{}, []headlessRow{}, "early-exit"}}
	if err := json.Unmarshal(raw, &h.scenario); err != nil {
		headlessAbort(err.Error())
	}
	s := h.scenario
	_, hasUI := s.Limits["ui"]
	battleLimit, hasBattle := s.Limits["battle"]
	if s.Schema != 1 || s.ID == "" || (s.Entry != "engine" && s.Entry != "game") ||
		s.Seed <= 0 || s.Seed >= IMax || !hasUI || !hasBattle ||
		battleLimit < 0 || s.Entry == "engine" && battleLimit == 0 ||
		s.Limits["ui"] < 0 || s.Limits["postmatch"] < 0 || s.Limits["pause"] < 0 ||
		s.Entry == "game" && s.Limits["ui"] < 1 || s.Entry == "engine" && s.Limits["postmatch"] != 0 ||
		s.PreventFrameSkip && (battleLimit == 0 || s.Delay != nil || s.Rollback != nil) ||
		(s.ObserveHelpers || s.ObserveDamage || s.ObserveCamera || s.ObserveEnvironmentColor || s.ObserveSpriteSelection || s.ObserveAnalogInput) && battleLimit == 0 ||
		s.ObserveContinueCredits && (s.Entry != "game" || s.Limits["postmatch"] == 0) ||
		s.Limits["pause"] > 0 && (s.Entry != "game" || battleLimit == 0 || s.Delay != nil || s.Rollback != nil) {
		headlessAbort("invalid reference scenario header")
	}
	for domain := range s.Limits {
		if _, known := h.input[domain]; !known {
			headlessAbort("unknown reference clock domain")
		}
	}
	if stop := s.Stop; stop != nil {
		limit := s.Limits[stop.Domain]
		valid := stop.Event != "" && stop.Tick == nil
		if stop.Tick != nil {
			valid = stop.Event == "" && *stop.Tick >= 0 && *stop.Tick < limit
		}
		if limit < 1 || !valid {
			headlessAbort("invalid reference stop")
		}
	}
	for _, row := range s.Input {
		domain, ok := h.input[row.Domain]
		if !ok || row.Tick < 0 || row.Tick >= s.Limits[row.Domain] || len(row.Players) != 2 {
			headlessAbort("invalid reference input row")
		}
		if _, exists := domain[row.Tick]; exists {
			headlessAbort("duplicate reference input row")
		}
		for _, bits := range row.Players {
			if bits < 0 || bits > 0x3fff {
				headlessAbort("invalid reference input bits")
			}
		}
		domain[row.Tick] = [2]int16{row.Players[0], row.Players[1]}
	}
	h.delayInput = headlessNetworkTape(s.Entry, s.Delay)
	h.rollbackInput = headlessNetworkTape(s.Entry, s.Rollback)
	referenceHeadless = h
}

func headlessNetworkTape(entry string, rows []headlessNetworkInput) map[[2]int][2]int16 {
	if rows == nil {
		return nil
	}
	if entry != "game" {
		headlessAbort("network input requires a game entry")
	}
	input := make(map[[2]int][2]int16, len(rows))
	for _, row := range rows {
		key := [2]int{row.Phase, row.Tick}
		_, duplicate := input[key]
		if duplicate || row.Phase < 0 || row.Tick < 0 || len(row.Players) != 2 ||
			row.Players[0] < 0 || row.Players[0] > 0x3fff || row.Players[1] < 0 || row.Players[1] > 0x3fff {
			headlessAbort("invalid or duplicate acceptance network input")
		}
		input[key] = [2]int16{row.Players[0], row.Players[1]}
	}
	return input
}

func headlessAbort(message string) {
	fmt.Fprintln(os.Stderr, "headless reference:", message)
	os.Exit(2)
}

func headlessSeed(l *lua.LState) {
	if h := referenceHeadless; h != nil {
		Srand(h.scenario.Seed)
		if h.scenario.Entry == "game" && h.scenario.ObserveWelcomeBoundary {
			h.observeWelcomeBoundary(l)
		}
		// The stock quick-match Lua path ends with os.exit and bypasses Go defers.
		l.SetField(l.GetGlobal("os"), "exit", l.NewFunction(func(l *lua.LState) int {
			code := l.OptInt(1, 0)
			if code != 0 {
				h.trace.Completion = "early-exit"
			}
			result := headlessFinish()
			l.Close()
			if code == 0 {
				code = result
			}
			os.Exit(code)
			return 0
		}))
	}
}

func (h *headlessObserver) observeWelcomeBoundary(l *lua.LState) {
	// Call the registered Go functions on the same Lua frame. Their arguments,
	// return values, and input consumption remain those of the stock bindings.
	modify := l.GetGlobal("modifyGameOption").(*lua.LFunction).GFunction
	l.SetGlobal("modifyGameOption", l.NewFunction(func(l *lua.LState) int {
		firstRun := l.Get(1) == lua.LString("Config.FirstRun") && l.Get(2) == lua.LFalse && sys.cfg.Config.FirstRun
		n := modify(l)
		if firstRun && !sys.cfg.Config.FirstRun {
			if main, ok := l.GetGlobal("main").(*lua.LTable); ok && main.RawGetString("group") == lua.LString("title_info") {
				if menu, ok := main.RawGetString("menu").(*lua.LTable); ok {
					if frame := headlessLuaCaller(l, menu.RawGetString("loop")); frame != nil {
						h.welcome = &headlessWelcome{}
						h.event("ui", "start", "welcome-first-run", map[string]any{"before": true, "after": false,
							"line": frame.CurrentLine, "input_tick": h.ticks["ui"] - 1})
					}
				}
			}
		}
		return n
	}))
	for _, name := range []string{"textImgReset", "esc", "getKey", "getInput", "resetTokenGuard"} {
		name := name
		binding := l.GetGlobal(name).(*lua.LFunction).GFunction
		l.SetGlobal(name, l.NewFunction(func(l *lua.LState) int {
			argc := l.GetTop()
			resultCount := binding(l)
			if h.welcome != nil {
				h.observeWelcomeBinding(l, name, argc, resultCount)
			}
			return resultCount
		}))
	}
}

func headlessLuaCaller(l *lua.LState, target lua.LValue) *lua.Debug {
	frame, ok := l.GetStack(1)
	if !ok {
		return nil
	}
	fn, err := l.GetInfo("fSl", frame, lua.LNil)
	if err != nil || fn != target {
		return nil
	}
	return frame
}

func headlessWelcomeCaller(l *lua.LState) *lua.Debug {
	if main, ok := l.GetGlobal("main").(*lua.LTable); ok {
		return headlessLuaCaller(l, main.RawGetString("f_warning"))
	}
	return nil
}

func (h *headlessObserver) observeWelcomeBinding(l *lua.LState, name string, argc, resultCount int) {
	frame := headlessWelcomeCaller(l)
	if frame == nil {
		return
	}
	w := h.welcome
	inputTick := h.ticks["ui"] - 1
	if !w.entered {
		if name == "textImgReset" && headlessInfoBoxVisible(l, l.GetGlobal("main").(*lua.LTable).RawGetString("f_warning")) {
			w.entered = true
			h.event("ui", "start", "welcome-enter", map[string]any{"line": frame.CurrentLine, "input_tick": inputTick})
		}
		return
	}
	if name == "resetTokenGuard" {
		for i := 1; ; i++ {
			local, value := l.GetLocal(frame, i)
			if local == "" {
				break
			}
			if ret, ok := value.(lua.LBool); local == "ret" && ok {
				decision := "cancel"
				if ret {
					decision = "confirm"
				}
				h.event("ui", "end", "welcome-dismissed", map[string]any{"line": frame.CurrentLine,
					"ret": bool(ret), "decision": decision, "refresh_count": w.refreshCount,
					"input_tick": w.inputTick, "source": w.readSource, "token": w.token, "controller": w.controller})
				break
			}
		}
		h.welcome = nil
		return
	}
	if resultCount != 1 || (name == "esc" || name == "getKey") && argc != 0 {
		return
	}
	values := map[string]any{"binding": name, "line": frame.CurrentLine, "input_tick": inputTick,
		"refresh_count": w.refreshCount}
	active, token, controller := false, "", 0
	switch name {
	case "getKey":
		token = string(l.Get(-1).(lua.LString))
		active = token != ""
		values["result"] = token
	case "esc", "getInput":
		active = l.Get(-1) == lua.LTrue
		values["result"] = active
		if name == "getInput" && active {
			// uiRawInput writes these fields immediately before returning true.
			token, controller = sys.uiLastInputToken, sys.lastInputController+1
		}
	default:
		return
	}
	if active {
		w.readSource, w.token, w.controller, w.inputTick = name, token, controller, inputTick
		values["token"], values["controller"] = token, controller
	}
	h.event("ui", "input", "welcome-input-read", values)
}

func (h *headlessObserver) buttons(domain string) [2]int16 {
	return h.input[domain][h.ticks[domain]]
}

func (h *headlessObserver) observedButtons(domain string) [2]int16 {
	var read func(int) [14]bool
	if replay := sys.replayFile; replay != nil {
		read = replay.readReplayInput
	} else if peer := sys.netConnection; peer != nil && h.delayInput != nil {
		read = peer.readNetInput
	} else {
		return h.buttons(domain)
	}
	var input [2]int16
	for controller := range input {
		var buttons InputBits
		buttons.KeysToBits(read(controller))
		input[controller] = int16(buttons)
	}
	return input
}

func headlessDelayStart(peer *NetConnection, seed int32) {
	if h := referenceHeadless; h != nil && (h.delayInput != nil || h.rollbackInput != nil) {
		if h.delayPeer != peer {
			h.delayPeer = peer
			h.delayPhase = -1
			h.delayResolved = -1
		}
		h.delayPhase++
		h.delayStart = peer.time
		h.delaySeed = seed
		h.rollbackPublished = false
	}
}

func headlessDelayButtons(localTime int32) (InputBits, bool) {
	h, peer := referenceHeadless, sys.netConnection
	if h == nil || h.delayInput == nil || peer == nil || h.delayPhase < 0 {
		return 0, false
	}
	slots := h.delayInput[[2]int{h.delayPhase, int(localTime - h.delayStart)}]
	if peer.host {
		return InputBits(slots[0]), true
	}
	return InputBits(slots[1]), true
}

func headlessRollbackActive(h *headlessObserver) bool {
	return h.rollbackInput != nil && h.delayPeer != nil && sys.rollback.netConnection == h.delayPeer
}

func headlessRollbackButtons(rs *RollbackSystem) ([]byte, bool) {
	h := referenceHeadless
	if h == nil || !headlessRollbackActive(h) {
		return nil, false
	}
	slots := h.rollbackInput[[2]int{h.delayPhase, int(rs.session.netTime)}]
	return append(writeI16(slots[rs.session.playerNo-1]), 0, 0, 0, 0, 0, 0), true
}

func headlessRollbackChecksum(rs *RollbackSession, checksum uint32) uint32 {
	if h := referenceHeadless; h != nil && headlessRollbackActive(h) {
		wire := rs.netTime - 1
		if int(wire) >= h.scenario.Limits["battle"]-h.ticks["battle"] {
			h.trace.Completion = "timeout"
			h.stopRequested = true
			sys.endMatch = true
		} else {
			if h.rollbackChecksums == nil {
				h.rollbackChecksums = make(map[int32]uint32)
			}
			// A resimulation rewrites the checksum alongside its replay input.
			h.rollbackChecksums[wire] = checksum
		}
	}
	return checksum
}

func headlessPublishRollback(rs *RollbackSession) {
	h := referenceHeadless
	if h == nil || !headlessRollbackActive(h) {
		return
	}
	defer func() { h.rollbackChecksums = nil }()
	for wire := int32(0); wire < rs.netTime && int(wire) < len(rs.replayInputs); wire++ {
		checksum, ok := h.rollbackChecksums[wire]
		if !ok {
			return
		}
		input := rs.replayInputs[wire]
		h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "battle", Phase: "rollback", Tick: h.ticks["battle"],
			Values: map[string]any{"network_phase": h.delayPhase, "wire_tick": wire, "checksum": checksum, "input": [2]InputBits{input[0], input[1]}}})
		h.ticks["battle"]++
	}
	h.rollbackPublished = rs.netTime > 0 && int(rs.netTime) <= len(rs.replayInputs)
}

func headlessAnyBattleButton() (pressed, scripted bool) {
	h := referenceHeadless
	if h == nil || h.stopRequested || h.scenario.Entry == "engine" && h.ticks["battle"] == 0 && !h.battleActive {
		return false, false
	}
	// Round settlement reads the upcoming tick before character input. Intro skip reads the same tick during the action.
	buttons := h.buttons("battle")
	// Physical anyButton uses the six attack buttons, without Start or the menu button.
	const attackButtons = IB_A | IB_B | IB_C | IB_X | IB_Y | IB_Z
	return InputBits(buttons[0]|buttons[1])&attackButtons != 0, true
}

func headlessLocalButtons(controller int, battle bool) ([14]bool, bool) {
	h := referenceHeadless
	if h == nil || controller < 0 {
		return [14]bool{}, false
	}
	if battle {
		if h.battleActive && controller < len(sys.inputRemap) {
			// The scene supplies physical inputs, including controller two mapped to fighter slot three.
			device := sys.inputRemap[controller]
			if device >= 0 && device < 2 {
				return InputBits(h.buttons("battle")[device]).BitsToKeys(), true
			}
		}
		// Hold neutral before the first battle tick and on devices outside the tape.
		return [14]bool{}, true
	}
	if controller >= 2 {
		return [14]bool{}, false
	}
	if h.postmatchPending != "" {
		return InputBits(h.buttons("postmatch")[controller]).BitsToKeys(), true
	}
	if h.pauseSampling {
		return InputBits(h.buttons("pause")[controller]).BitsToKeys(), true
	}
	if h.battleMotifDue && !h.stopRequested && (h.scenario.Limits["pause"] > 0 || sys.motif.di.active) {
		// Dialogue and pause commands read the battle input from the motif's own command list.
		return InputBits(h.input["battle"][h.ticks["battle"]-1][controller]).BitsToKeys(), true
	}
	if h.scenario.Entry == "game" {
		if sys.storyboard.active {
			// The storyboard and refresh both read the keyboard between event polls.
			// The preceding refresh's input stays held for both reads.
			return InputBits(h.input["ui"][h.ticks["ui"]-1][controller]).BitsToKeys(), true
		}
		if h.uiActive {
			return InputBits(h.buttons("ui")[controller]).BitsToKeys(), true
		}
	}
	return [14]bool{}, false
}

func (h *headlessObserver) event(domain, phase, key string, values map[string]any) {
	// A transition after the last captured frame belongs to that final frame.
	tick := h.ticks[domain]
	if tick >= h.scenario.Limits[domain] {
		tick = h.scenario.Limits[domain] - 1
	}
	if tick < 0 {
		return
	}
	h.trace.Events = append(h.trace.Events, headlessRow{Domain: domain, Phase: phase, Tick: tick, Key: key, Values: values})
	if stop := h.scenario.Stop; stop != nil && stop.Domain == domain && stop.Event == key {
		h.trace.Completion = "complete"
		h.stopRequested = true
	}
}

func (h *headlessObserver) stopAtTick(domain string) bool {
	stop := h.scenario.Stop
	if h.stopRequested || stop == nil || stop.Domain != domain || stop.Tick == nil || *stop.Tick != h.ticks[domain] {
		return false
	}
	h.trace.Completion = "complete"
	h.stopRequested = true
	return true
}

func headlessUIBegin() {
	h := referenceHeadless
	if h == nil || h.scenario.Entry != "game" {
		return
	}
	if h.stopRequested {
		return
	}
	if h.ticks["ui"] >= h.scenario.Limits["ui"] {
		h.trace.Completion = "timeout"
		h.stopRequested = true
		return
	}
	h.uiActive = true
}

func headlessStackContains(l *lua.LState, target lua.LValue) bool {
	if _, ok := target.(*lua.LFunction); !ok {
		return false
	}
	for depth := 0; ; depth++ {
		frame, ok := l.GetStack(depth)
		if !ok {
			return false
		}
		fn, err := l.GetInfo("f", frame, lua.LNil)
		if err == nil && fn == target {
			return true
		}
	}
}

func headlessArcadeIntro(l *lua.LState) bool {
	if sys.gameMode != "arcade" || sys.matchNo != 1 || sys.continueFlg {
		return false
	}
	if !headlessStackContains(l, l.GetGlobal("launchStoryboard")) {
		return false
	}
	for depth := 0; ; depth++ {
		frame, ok := l.GetStack(depth)
		if !ok {
			return false
		}
		// The pinned campaign script also calls launchStoryboard for endings.
		// Only its character-intro call site has this source location.
		if _, err := l.GetInfo("Sl", frame, lua.LNil); err == nil &&
			frame.Source == "@external/script/default.lua" && frame.CurrentLine == 8 {
			return true
		}
	}
}

// Read the active f_createMenu frame. Its visible-item table supplies the real item ID after filtering.
func headlessMenuFocus(l *lua.LState) string {
	for depth := 0; ; depth++ {
		frame, ok := l.GetStack(depth)
		if !ok {
			return ""
		}
		var items *lua.LTable
		var cursor int
		var menuFrame bool
		for i := 1; ; i++ {
			name, value := l.GetLocal(frame, i)
			if name == "" {
				break
			}
			switch name {
			case "cursorPosY":
				menuFrame = true
			case "item":
				if n, ok := value.(lua.LNumber); ok {
					cursor = int(n)
				}
			case "t":
				items, _ = value.(*lua.LTable)
			}
		}
		if menuFrame && items != nil && cursor > 0 {
			if item, ok := items.RawGetInt(cursor).(*lua.LTable); ok {
				if name, ok := item.RawGetString("itemname").(lua.LString); ok {
					return string(name)
				}
			}
		}
	}
}

func headlessInfoBoxVisible(l *lua.LState, warning lua.LValue) bool {
	motif, ok := l.GetGlobal("motif").(*lua.LTable)
	if !ok {
		return false
	}
	info, ok := motif.RawGetString("infobox").(*lua.LTable)
	if !ok {
		return false
	}
	text, ok := info.RawGetString("text").(*lua.LTable)
	if !ok {
		return false
	}
	// The title help uses the shared warning loop with the InfoBox's own text sprite.
	sprite, ok := text.RawGetString("TextSpriteData").(*lua.LUserData)
	if !ok {
		return false
	}
	for depth := 0; ; depth++ {
		frame, ok := l.GetStack(depth)
		if !ok {
			return false
		}
		fn, err := l.GetInfo("f", frame, lua.LNil)
		if err != nil || fn != warning {
			continue
		}
		for i := 1; ; i++ {
			name, value := l.GetLocal(frame, i)
			if name == "" {
				return false
			}
			if name == "textData" && value == sprite {
				return true
			}
		}
	}
}

func headlessUIEnd(l *lua.LState) {
	h := referenceHeadless
	if h == nil || !h.uiActive {
		return
	}
	h.uiActive = false
	group, stage, presentation := "", "", ""
	var ranking *MotifHiscore
	demoRanking := false
	if main, ok := l.GetGlobal("main").(*lua.LTable); ok {
		if value, ok := main.RawGetString("group").(lua.LString); ok {
			group = string(value)
		}
		if menu, ok := main.RawGetString("menu").(*lua.LTable); ok && group == "title_info" && sys.gameMode == "" &&
			headlessStackContains(l, menu.RawGetString("loop")) {
			stage = "title"
			if headlessInfoBoxVisible(l, main.RawGetString("f_warning")) {
				stage = "info-box"
			}
		}
		if sys.replayFile == nil && headlessStackContains(l, main.RawGetString("f_replay")) {
			stage = "replay-select"
		}
		if sys.motif.hi.active {
			stage = "ranking"
			ranking = &sys.motif.hi
			demoRanking = headlessStackContains(l, main.RawGetString("f_demoStart"))
		} else if h.demoRanking && sys.storyboard.active {
			stage = "opening"
		}
		if headlessStackContains(l, main.RawGetString("f_loadingRefresh")) {
			presentation = "loading"
		} else if sys.storyboard.active && headlessStackContains(l, main.RawGetString("f_storyboard")) {
			presentation = "opening"
			if headlessArcadeIntro(l) {
				presentation = "intro"
				// runStoryboard reads the previous refresh's held buttons. The
				// first intro refresh presents the scene before its own input sample.
				if h.uiArcadeIntro {
					stage = "intro"
				}
			}
		}
	}
	h.uiArcadeIntro = presentation == "intro"
	if start, ok := l.GetGlobal("start").(*lua.LTable); ok {
		if headlessStackContains(l, start.RawGetString("f_selectScreen")) {
			stage = "select"
		} else if sys.gameMode == "arcade" && headlessStackContains(l, start.RawGetString("f_selectVersus")) {
			stage = "versus"
		}
	}
	input := map[string]any{"input": h.buttons("ui")}
	if stage != "" {
		input["stage"] = stage
	}
	focus := ""
	if stage != "select" && group != "" && sys.gameMode == "" {
		if focus = headlessMenuFocus(l); focus != "" {
			input["selected"] = focus
		}
	}
	h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "ui", Phase: "input", Tick: h.ticks["ui"], Values: input})
	if stage != h.uiStage && stage != "" {
		h.event("ui", "input", "ui-stage", map[string]any{"stage": stage})
		if stage == "info-box" {
			h.event("ui", "input", "info-box-open", map[string]any{"stage": stage, "selected": focus})
		} else if h.uiStage == "info-box" && stage == "title" {
			h.event("ui", "input", "info-box-dismissed", map[string]any{"stage": stage, "selected": focus})
		}
		if stage == "select" {
			h.event("ui", "input", "selection-open", map[string]any{"stage": stage})
		} else if stage == "title" && h.matchResult {
			h.event("ui", "input", "title-return", map[string]any{"stage": stage})
		} else if stage == "title" {
			h.event("ui", "input", "title", map[string]any{"stage": stage})
		}
	}
	if stage == "replay-select" && h.replayEnded {
		h.replayEnded = false
		h.event("ui", "input", "replay-return", map[string]any{"stage": stage})
	}
	if demoRanking && !h.demoRanking {
		h.demoRanking = true
		rows := make([]map[string]any, 0, len(ranking.rows))
		for _, row := range ranking.rows {
			rows = append(rows, map[string]any{"name": row.name, "score": row.score,
				"time": row.time, "win": row.win, "chars": row.chars})
		}
		h.event("ui", "end", "demo-ranking", map[string]any{"mode": ranking.mode, "read_only": !ranking.input, "rows": rows})
	}
	if stage == "title" && h.demoReturning {
		h.demoReturning = false
		h.event("ui", "end", "demo-title-return", map[string]any{"stage": stage})
		if h.demoRanking {
			h.event("ui", "end", "demo-cycle-complete", map[string]any{"stage": stage})
		}
		h.demoRanking = false
	}
	if peer := sys.netConnection; stage == "select" && peer != nil && peer == h.delayPeer &&
		peer.st == NS_Playing && h.delayResolved >= 0 && h.delayPhase > h.delayResolved &&
		(h.rollbackInput == nil || peer.time > h.delayStart+1) {
		h.delayResolved = -1
		h.event("ui", "input", "netplay-return", map[string]any{"seed": h.delaySeed, "pre_match_time": peer.preMatchTime})
	}
	h.uiStage = stage
	o := map[string]any{"group": group, "mode": sys.gameMode, "frame_counter": sys.frameCounter,
		"ui_frame_counter": sys.uiFrameCounter, "session_clock": sys.frameCounter, "input": h.buttons("ui")}
	if presentation == "" {
		presentation = stage
	}
	if presentation != "" {
		o["stage"] = presentation
	}
	if ranking != nil {
		o["ranking"] = map[string]any{"mode": ranking.mode, "place": ranking.place, "editing": ranking.input,
			"initials": buildNameFromLetters(&sys.motif, ranking.letters)}
	}
	sys.selMutex.RLock()
	selections := [2][][2]int{}
	for i, team := range sys.sel.selected {
		selections[i] = append([][2]int{}, team...)
	}
	o["selected"] = selections
	o["selected_stage"] = sys.sel.selectedStageNo
	sys.selMutex.RUnlock()
	if sys.gameMode != h.uiMode {
		h.event("ui", "end", "mode_changed", map[string]any{"mode": sys.gameMode})
		h.uiMode = sys.gameMode
	}
	if group != h.uiGroup {
		h.event("ui", "end", "group_changed", map[string]any{"group": group})
		h.uiGroup = group
	}
	if h.endedMatch {
		h.event("ui", "end", "return_to_ui", map[string]any{"group": group, "mode": sys.gameMode})
		h.endedMatch = false
	}
	h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "ui", Phase: "end", Tick: h.ticks["ui"], Values: o})
	if w := h.welcome; w != nil && w.entered {
		if frame := headlessWelcomeCaller(l); frame != nil {
			w.refreshCount++
			h.event("ui", "end", "welcome-refresh", map[string]any{"line": frame.CurrentLine,
				"refresh_count": w.refreshCount, "draw_flushed": !sys.frameSkip})
		}
	}
	h.stopAtTick("ui")
	h.ticks["ui"]++
}

func headlessPostmatchBegin(m *Motif) {
	h := referenceHeadless
	if h == nil || h.scenario.Limits["postmatch"] == 0 || h.stopRequested || headlessRollbackActive(h) {
		return
	}
	var stage string
	switch {
	case m.vi.active:
		stage = "victory"
	case m.wi.active:
		stage = "results"
	case m.co.active:
		stage = "continue"
	default:
		h.postmatchStage = ""
		return
	}
	if h.ticks["postmatch"] == h.scenario.Limits["postmatch"] {
		h.trace.Completion = "timeout"
		h.stopRequested = true
		return
	}
	h.postmatchPending = stage
	if h.scenario.ObserveContinueCredits {
		// MotifContinue.step resolves the selection and updates sys.credits in this frame.
		h.continueUndecided = m.co.active && !m.co.selected
		h.continueCredits = sys.credits
	}
}

func headlessPostmatchEnd() {
	h := referenceHeadless
	if h == nil || h.postmatchPending == "" {
		return
	}
	stage := h.postmatchPending
	h.postmatchPending = ""
	h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "postmatch", Phase: "input", Tick: h.ticks["postmatch"],
		Values: map[string]any{"stage": stage, "input": h.observedButtons("postmatch"), "ui_frame_counter": sys.uiFrameCounter}})
	if stage != h.postmatchStage {
		h.postmatchStage = stage
		h.event("postmatch", "input", "postmatch-stage", map[string]any{"stage": stage})
		if stage == "continue" {
			h.event("postmatch", "input", "continue-open", map[string]any{"stage": stage})
		}
	}
	if h.continueUndecided && sys.motif.co.selected {
		h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "postmatch", Phase: "continue-credits",
			Tick: h.ticks["postmatch"], Values: map[string]any{"before": h.continueCredits, "after": sys.credits, "accepted": sys.continueFlg}})
	}
	h.stopAtTick("postmatch")
	h.ticks["postmatch"]++
}

func headlessPauseBegin(s *System) {
	h := referenceHeadless
	if h == nil || h.stopRequested || h.scenario.Limits["pause"] == 0 || !s.motif.me.active {
		return
	}
	tick := h.ticks["pause"]
	if tick == h.scenario.Limits["pause"] {
		h.trace.Completion = "timeout"
		h.stopRequested = true
		s.endMatch = true
		return
	}
	h.pauseSampling = true
	h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "pause", Phase: "input", Tick: tick,
		Values: map[string]any{"stage": "pause", "session_clock": s.frameCounter, "selected": headlessPauseFocus(s),
			"game_time": s.gameTime(), "battle_tick": h.ticks["battle"] - 1, "input": h.buttons("pause")}})
}

func headlessPauseFocus(s *System) any {
	if s.motif.me.state == ME_OpeningOut || s.motif.me.state == ME_ClosingIn {
		return nil
	}
	menu, ok := s.luaLState.GetGlobal("menu").(*lua.LTable)
	if !ok {
		return nil
	}
	active, ok := menu.RawGetString("_lastMenuTbl").(*lua.LTable)
	if !ok {
		return nil
	}
	items, hasItems := active.RawGetString("items").(*lua.LTable)
	cursor, hasCursor := active.RawGetString("item").(lua.LNumber)
	if hasItems && hasCursor {
		if item, ok := items.RawGetInt(int(cursor)).(*lua.LTable); ok {
			if name, ok := item.RawGetString("itemname").(lua.LString); ok {
				return string(name)
			}
		}
	}
	return nil
}

func headlessPauseEnd(s *System) {
	h := referenceHeadless
	if h == nil || h.stopRequested || h.scenario.Limits["pause"] == 0 {
		return
	}
	if h.pauseSampling {
		h.pauseSampling = false
		if !s.motif.me.active {
			h.uiStage = ""
			h.event("pause", "input", "pause-close", map[string]any{"stage": "pause"})
		}
		h.stopAtTick("pause")
		h.ticks["pause"]++
	} else if s.motif.me.active && h.battleMotifDue {
		// The opening menu was triggered by the action's last sampled battle tick.
		h.ticks["battle"]--
		h.event("battle", "motif-end", "pause-open", map[string]any{"stage": "pause"})
		h.ticks["battle"]++
	}
	if h.stopRequested {
		s.endMatch = true
	}
}

func headlessBattleBegin(s *System) {
	h := referenceHeadless
	if h == nil || h.stopRequested || headlessRollbackActive(h) ||
		(s.roundState() != 2 && h.ticks["battle"] == 0 && h.scenario.Entry == "engine") {
		return
	}
	if h.ticks["battle"] >= h.scenario.Limits["battle"] {
		h.trace.Completion = "timeout"
		h.stopRequested = true
		return
	}
	h.battleActive = true
	if h.scenario.ObserveAnalogInput {
		h.battleAnalog = [2]*[6]int8{}
		h.battleReplayOffset = nil
	}
	if h.scenario.ObserveCommand != "" {
		h.scriptStart = [2]*headlessScriptStart{}
		h.commandCompleted = [2]bool{}
	}
	h.collisionPending = true
	h.collisionTick = h.ticks["battle"]
	h.collisionEngineTick = s.tickCount
	if s.gameMode == "demo" && !h.demoRunning && len(s.chars[0]) > 0 && len(s.chars[1]) > 0 && s.stage != nil {
		h.demoRunning = true
		first, second := s.chars[0][0].gi(), s.chars[1][0].gi()
		h.event("battle", "demo", "demo-start", map[string]any{
			"fighters": [2]string{filepath.ToSlash(first.def), filepath.ToSlash(second.def)},
			"palettes": [2]int32{first.palno, second.palno}, "ai": [2]float32{s.aiLevel[0], s.aiLevel[1]},
			"stage": filepath.ToSlash(s.stage.def), "bars": s.fightScreen.bars,
		})
	}
	// Each tick owns its sample. CommandList.InputUpdate fills CPU slots before character actions.
	sample := h.observedButtons("battle")
	h.battleInput = &sample
	h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "battle", Phase: "input",
		Tick: h.ticks["battle"], Values: map[string]any{
			"engine_tick": s.tickCount, "input": h.battleInput, "game_time": s.gameTime(), "frame_skipped": s.frameSkip,
			"session_clock": s.frameCounter,
		}})
	if h.ticks["battle"] == 0 {
		sizes := [2]int32{1, 1}
		for side, mode := range s.tmode {
			switch mode {
			case TM_Simul, TM_Tag:
				sizes[side] = s.numSimul[side]
			case TM_Turns:
				sizes[side] = s.numTurns[side]
			}
		}
		h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "battle", Phase: "lineup", Tick: 0,
			Values: map[string]any{"team_modes": s.tmode, "team_sizes": sizes}})
	}
	h.partnerInputs = nil
	for slot := 2; slot < MaxSimul*2; slot++ {
		if headlessBattleRoot(s, slot) != nil {
			h.partnerInputs = append(h.partnerInputs, headlessPartnerInput{Slot: slot + 1})
		}
	}
	if len(h.partnerInputs) > 0 {
		h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "battle", Phase: "partner-input",
			Tick: h.ticks["battle"], Values: map[string]any{"partners": h.partnerInputs}})
	}
}

func headlessCommandCompleted(list *CommandList, name string) {
	h := referenceHeadless
	if h == nil || !h.battleActive || h.scenario.ObserveCommand == "" || h.scenario.ObserveCommand != name {
		return
	}
	for slot := range h.commandCompleted {
		if c := headlessBattleRoot(&sys, slot); c != nil && len(c.cmd) > slot && &c.cmd[slot] == list {
			h.commandCompleted[slot] = true
		}
	}
}

func headlessObserveScriptStart(c *Char) {
	h := referenceHeadless
	slot := c.playerNo
	if h == nil || !h.battleActive || h.scenario.ObserveCommand == "" ||
		slot < 0 || slot >= len(h.scriptStart) || headlessBattleRoot(&sys, slot) != c || len(c.cmd) <= slot {
		return
	}
	name := h.scenario.ObserveCommand
	sample := &headlessScriptStart{
		State: c.ss.no, StateTime: c.ss.time, MoveHit: c.moveHit(), MoveGuarded: c.moveGuarded(),
		HitPauseTime: c.hitPauseTime, Facing: c.facing, Commands: []string{}, CompletedCommands: []string{},
	}
	if c.cmd[slot].GetState(name) {
		sample.Commands = append(sample.Commands, name)
	}
	if h.commandCompleted[slot] {
		sample.CompletedCommands = append(sample.CompletedCommands, name)
		h.commandCompleted[slot] = false
	}
	h.scriptStart[slot] = sample
}

type headlessPartnerInput struct {
	Slot    int    `json:"slot"`
	Buttons *int16 `json:"buttons"`
}

func headlessBattleButtons(char *Char, keys [14]bool, isAI bool) {
	h := referenceHeadless
	if h == nil || !h.battleActive || char == nil || char.helperIndex != 0 || char.playerNo < 0 {
		return
	}
	var bits InputBits
	bits.KeysToBits(keys)
	sample := int16(bits)
	if char.playerNo < len(h.battleInput) {
		if isAI {
			h.battleInput[char.playerNo] = sample
		}
		return
	}
	for index := range h.partnerInputs {
		if h.partnerInputs[index].Slot == char.playerNo+1 {
			h.partnerInputs[index].Buttons = &sample
			return
		}
	}
}

// Observe only raw signed bytes the public replay path supplied to a primary fighter.
func headlessBattleReplayAnalog(c *Char, replay *ReplayFile, sample [6]int8) {
	h := referenceHeadless
	if h == nil || !h.scenario.ObserveAnalogInput || !h.battleActive || c == nil ||
		c.playerNo < 0 || c.playerNo >= len(h.battleAnalog) || headlessBattleRoot(&sys, c.playerNo) != c {
		return
	}
	h.battleAnalog[c.playerNo] = &sample
	if h.replayAnalogSource == replay {
		h.battleReplayOffset = h.replayAnalogOffset
	}
}

// The reader's cursor is after the complete frame. Marker-neutral or partial reads have no frame.
func headlessReplayAnalogFrame(replay *ReplayFile, complete bool) {
	h := referenceHeadless
	if h == nil || !h.scenario.ObserveAnalogInput {
		return
	}
	h.replayAnalogSource = replay
	h.replayAnalogOffset = nil
	if complete {
		if end, err := replay.file.Seek(0, io.SeekCurrent); err == nil {
			start := end - int64(len(replay.ibit)*REPLAY_INPUT_BYTES)
			h.replayAnalogOffset = &start
		}
	}
}

func headlessReplayEnd() {
	if h := referenceHeadless; h != nil {
		h.replayEnded = true
	}
}

func headlessMatchResolved(s *System) {
	h := referenceHeadless
	if h == nil || h.stopRequested || h.ticks["battle"] == 0 {
		return
	}
	if s.netConnection != nil && s.netConnection == h.delayPeer && s.gameMode == "netplayversus" {
		h.delayResolved = h.delayPhase
	}
	// runNextRound hands the result to the motif after the last battle sample.
	h.ticks["battle"]--
	winner := s.winnerTeam()
	if winner == 0 {
		winner = -1
	}
	h.event("battle", "resolution", "match-resolved", map[string]any{"winner": winner, "wins": s.wins})
	h.ticks["battle"]++
}

type headlessPartnerObservation struct {
	Slot   int            `json:"slot"`
	Sample map[string]any `json:"sample"`
}

func headlessBattleRoot(s *System, slot int) *Char {
	// TurnsLoading stages its reserve (and then the retired fighter) off the
	// battlefield in slot 3 or 4. Skip that slot before reading the loader's data.
	if slot >= 2 && slot < 4 && s.cfg.Config.TurnsLoading && s.tmode[slot&1] == TM_Turns {
		return nil
	}
	if len(s.chars[slot]) == 0 {
		return nil
	}
	return s.chars[slot][0]
}

func headlessRoster(s *System, sample func(*Char) map[string]any) ([]any, []headlessPartnerObservation) {
	players := make([]any, 2)
	partners := make([]headlessPartnerObservation, 0)
	for slot := 0; slot < MaxSimul*2; slot++ {
		root := headlessBattleRoot(s, slot)
		if root == nil {
			continue
		}
		fighter := sample(root)
		if slot < len(players) {
			players[slot] = fighter
		} else {
			partners = append(partners, headlessPartnerObservation{Slot: slot + 1, Sample: fighter})
		}
	}
	return players, partners
}

func headlessObserveBoxes(s *System, phase string) {
	h := referenceHeadless
	if h == nil {
		return
	}
	if phase == "collision" {
		h.contacts = nil
		h.objectContacts = nil
	}
	// During slowdown tickNextFrame can run on a later presentation pass
	// while tickCount still identifies the original action.
	if !h.collisionPending || h.collisionEngineTick != s.tickCount {
		return
	}
	readBoxes := func(c *Char) map[string]any {
		boxes := map[string]any{"attack": c.getClsn(1), "hurt": c.getClsn(2), "scale": c.clsnScale,
			"angle": c.clsnAngle, "facing": c.facing,
			"origin": [2]float32{c.pos[0]*c.localscl + c.offsetX()*c.localscl, c.pos[1]*c.localscl + c.offsetY()*c.localscl}}
		if c.anim != nil {
			boxes["air_element"] = c.anim.curelem
		}
		return boxes
	}
	players, partners := headlessRoster(s, readBoxes)
	values := map[string]any{"engine_tick": s.tickCount, "players": players, "partners": partners}
	if !h.battleActive {
		values["session_clock"] = s.frameCounter
	}
	if phase == "collision" {
		contacts := []headlessContact{}
		h.contacts = &contacts
		values["resolved_contacts"] = h.contacts
		values["frame_skipped"] = s.frameSkip
		if h.scenario.ObserveHelpers {
			contacts := []headlessObjectContact{}
			h.objectContacts = &contacts
			h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "battle", Phase: "object-contacts",
				Tick: h.collisionTick, Values: map[string]any{"contacts": h.objectContacts}})
		}
	} else {
		h.collisionPending = false
		if h.scenario.ObserveHelpers {
			helpers := make([]map[string]any, 0)
			for _, c := range s.charList.creationOrder {
				if c.helperIndex != 0 && c.teamside >= 0 && !c.csf(CSF_destroy) {
					helpers = append(helpers, map[string]any{"id": c.id, "sample": readBoxes(c)})
				}
			}
			values["helpers"] = helpers
		}
	}
	h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "battle", Phase: phase,
		Tick: h.collisionTick, Values: values})
}

func headlessHitContact(attacker, target *Char, projectile *Projectile, hitResult int32) {
	h := referenceHeadless
	if h == nil || h.contacts == nil {
		return
	}
	contact := headlessContact{Attacker: attacker.playerNo + 1, Target: target.playerNo + 1, Guarded: Abs(hitResult) == 2}
	if projectile == nil {
		contact.Reversed = attacker.hitdef.reversal_attr > 0 && Abs(hitResult) == 1
	} else {
		id := projectile.id
		contact.ProjectileID = &id
	}
	*h.contacts = append(*h.contacts, contact)
	if h.objectContacts != nil {
		*h.objectContacts = append(*h.objectContacts, headlessObjectContact{contact, attacker.id, target.id})
	}
}

func headlessBattleEnd(s *System) {
	h := referenceHeadless
	if h == nil {
		return
	}
	if !h.battleActive {
		if h.battleEndPending && !h.collisionPending && h.collisionEngineTick == s.tickCount {
			h.observeBattleState(s, "end", h.collisionTick)
			h.battleEndPending = false
		}
		h.finishBattleStop(s)
		return
	}
	if h.scenario.ObserveCommand != "" {
		h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "battle", Phase: "script-start",
			Tick: h.ticks["battle"], Values: map[string]any{"players": h.scriptStart}})
	}
	if h.scenario.ObserveAnalogInput {
		h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "battle", Phase: "analog-input",
			Tick: h.ticks["battle"], Values: map[string]any{"engine_tick": s.tickCount,
				"players": h.battleAnalog, "replay_frame_offset": h.battleReplayOffset}})
	}
	h.battleActive = false
	h.battleMotifDue = true
	h.battleEndPending = h.collisionPending
	phase := "end"
	if h.battleEndPending {
		phase = "action-end"
	}
	h.observeBattleState(s, phase, h.ticks["battle"])
	if !h.battleStarted && s.roundState() == 2 {
		if h.scenario.ObserveMatchLineup && h.scenario.Entry == "game" && s.stage != nil && s.stage.def != "" {
			firstRoot, secondRoot := headlessBattleRoot(s, 0), headlessBattleRoot(s, 1)
			if firstRoot != nil && secondRoot != nil {
				first, second := firstRoot.gi(), secondRoot.gi()
				if first.def != "" && second.def != "" {
					h.trace.Observations = append(h.trace.Observations, headlessRow{
						Domain: "battle", Phase: "match-lineup", Tick: h.ticks["battle"], Values: map[string]any{
							"fighters": [2]string{filepath.ToSlash(first.def), filepath.ToSlash(second.def)},
							"palettes": [2]int32{first.palno, second.palno},
							"stage":    filepath.ToSlash(s.stage.def),
						}})
				}
			}
		}
		h.event("battle", "end", "battle-start", map[string]any{"round": s.roundNo})
		h.battleStarted = true
	}
	if stop := h.scenario.Stop; stop != nil && stop.Domain == "battle" && stop.Tick != nil &&
		*stop.Tick == h.ticks["battle"] {
		h.battleStopPending = true
	}
	h.ticks["battle"]++
	if h.scenario.Entry == "engine" && h.scenario.Stop == nil && h.ticks["battle"] == h.scenario.Limits["battle"] {
		h.battleStopPending = true
	}
	h.finishBattleStop(s)
}

func (h *headlessObserver) observeBattleState(s *System, phase string, tick int) {
	players, partners := headlessRoster(s, func(c *Char) map[string]any {
		player := map[string]any{"state": c.ss.no, "state_time": c.ss.time, "action": c.animNo,
			"position": c.pos, "facing": c.facing, "life": c.life, "power": c.getPower(), "hit_pause_time": c.hitPauseTime,
			"guarded": c.ghv.guarded, "hit_time": c.ghv.hittime}
		if c.anim != nil {
			player["air_element"] = c.anim.curelem
			player["air_element_time"] = c.anim.curelemtime
			player["draw_element"] = c.anim.drawidx
		}
		return player
	})
	values := map[string]any{"engine_tick": s.tickCount, "round_state": s.roundState(), "time": s.curRoundTime, "mode": s.gameMode,
		"rng_state": s.randseed, "input": h.battleInput, "players": players, "partners": partners}
	if h.battleEndPending {
		values["session_clock"] = s.frameCounter
	}
	h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "battle", Phase: phase, Tick: tick, Values: values})
	if phase == "end" && h.scenario.ObserveCamera {
		// Same stage coordinate space as System.draw. ZoomEffect.apply reads the
		// current values only. Do not call action, Update or draw from the observer.
		c, unit := s.cam, s.stage.localscl
		left := c.Pos[0] - c.halfWidth/c.Scale
		right := left + s.gameWidth/c.Scale
		x, y, zoom := s.zoom.apply(c.Pos[0], c.Pos[1], c.Scale/c.BaseScale())
		h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "battle", Phase: "camera", Tick: tick,
			Values: map[string]any{
				"engine_tick": s.tickCount, "center": [2]float32{c.Pos[0] / unit, c.Pos[1] / unit},
				"scale": c.Scale, "base_scale": c.BaseScale(), "viewport": [2]float32{left / unit, right / unit},
				"offset": [2]float32{c.Offset[0] / unit, c.Offset[1] / unit},
				"anchor_y": c.zoomanchorcorrection / unit, "draw": [3]float32{x / unit, y / unit, zoom},
			}})
	}
	if phase == "end" && h.scenario.ObserveEnvironmentColor {
		var effect any
		if s.envcol_time != 0 {
			effect = map[string]any{"color": s.envcol, "time": s.envcol_time, "under": s.envcol_under}
		}
		h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "battle", Phase: "environment-color", Tick: tick,
			Values: map[string]any{"effect": effect}})
	}
	if phase == "end" && h.scenario.ObserveSpriteSelection {
		players, partners := headlessRoster(s, func(c *Char) map[string]any {
			anim := c.anim
			if anim != nil && c.animNo >= 0 && anim.spr == nil && c.animBackup != nil {
				anim = c.animBackup
			}
			var sprite any
			if anim != nil && anim.spr != nil {
				sprite = [2]uint16{anim.spr.Group, anim.spr.Number}
			}
			return map[string]any{"sprite": sprite}
		})
		h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "battle", Phase: "sprite-selection", Tick: tick,
			Values: map[string]any{"players": players, "partners": partners}})
	}
	if phase == "end" && h.scenario.ObserveDamage {
		players, partners := headlessRoster(s, func(c *Char) map[string]any {
			return map[string]any{"life": c.life, "alive": c.alive(), "pending_damage": c.ghv.damage,
				"hit_damage": c.ghv.hitdamage, "guard_damage": c.ghv.guarddamage, "kill": c.ghv.kill,
				"guard_ko": c.ghv.guardko, "guarded": c.ghv.guarded}
		})
		h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "battle", Phase: "damage", Tick: tick,
			Values: map[string]any{"players": players, "partners": partners}})
	}
	if phase == "end" && h.scenario.ObserveHelpers {
		helpers := make([]map[string]any, 0)
		for _, c := range s.charList.creationOrder {
			if c.helperIndex == 0 || c.csf(CSF_destroy) {
				continue
			}
			helpers = append(helpers, map[string]any{
				"id": c.id, "root_id": s.chars[c.playerNo][0].id, "parent_id": c.parentId, "helper_id": c.helperId,
				"helper_type": c.helperType, "team_side": c.teamside + 1, "slot": c.playerNo + 1,
				"clsn_proxy": c.isclsnproxy, "own_clsn_scale": c.ownclsnscale, "state": c.ss.no, "state_time": c.ss.time,
				"action": c.animNo, "facing": c.facing, "life": c.life, "power": c.getPower(), "hit_pause_time": c.hitPauseTime,
				"position": c.pos, "velocity": c.vel, "size_box": c.sizeToBox(),
				"target_ids": append([]int32{}, c.targets...), "binder_id": c.bindToId, "bind_time": c.bindTime,
				"target_bound": c.isTargetBound(),
			})
		}
		h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "battle", Phase: "helpers", Tick: tick,
			Values: map[string]any{"helpers": helpers}})
	}
	if phase == "end" && (s.tmode[0] == TM_Tag || s.tmode[1] == TM_Tag) {
		h.observeTagState(s, tick)
	}
	if phase == "end" && len(partners) > 0 {
		players, partners := headlessRoster(s, func(c *Char) map[string]any {
			return map[string]any{"down_time": c.ghv.down_recovertime, "fall_count": c.ghv.fallcount}
		})
		h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "battle", Phase: "recovery", Tick: tick,
			Values: map[string]any{"players": players, "partners": partners}})
	}
}

func (h *headlessObserver) observeTagState(s *System, tick int) {
	fighters := make([]map[string]any, 0)
	for slot := 0; slot < MaxSimul*2; slot++ {
		fighter := headlessBattleRoot(s, slot)
		if fighter == nil {
			continue
		}
		side := int(fighter.teamside)
		if side < 0 || side >= len(s.tmode) || s.tmode[side] != TM_Tag {
			continue
		}
		fighters = append(fighters, map[string]any{"slot": slot + 1, "leader": s.teamLeader[side] + 1,
			"standby": fighter.scf(SCF_standby), "control": fighter.ctrl()})
	}
	h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "battle", Phase: "tag", Tick: tick,
		Values: map[string]any{"fighters": fighters}})
}

func (h *headlessObserver) finishBattleStop(s *System) {
	if !h.battleStopPending || h.collisionPending || h.battleEndPending || h.stopRequested {
		return
	}
	h.battleStopPending = false
	h.trace.Completion = "complete"
	h.stopRequested = true
	s.endMatch = true
}

func headlessBattleMotifEnd(s *System) {
	h := referenceHeadless
	if h == nil || !h.battleMotifDue {
		return
	}
	h.battleMotifDue = false
	h.trace.Observations = append(h.trace.Observations, headlessRow{Domain: "battle", Phase: "motif-end",
		Tick: h.ticks["battle"] - 1, Values: map[string]any{"rng_state": s.randseed, "dialogue_active": s.motif.di.active}})
}

func headlessMatchEnd(winner int32) {
	h := referenceHeadless
	if h == nil || h.stopRequested {
		return
	}
	h.endedMatch = true
	h.matchResult = winner >= 0
	if h.scenario.Limits["pause"] > 0 {
		h.battleStarted = false
	}
	tick := h.ticks["battle"]
	if tick != 0 {
		h.ticks["battle"]--
	}
	if h.rollbackPublished && winner >= 0 && sys.netConnection == h.delayPeer && sys.gameMode == "netplayversus" {
		h.delayResolved = h.delayPhase
		h.event("battle", "rollback", "rollback-result", map[string]any{"winner": winner})
	}
	key := "match_complete"
	if winner < 0 {
		key = "match_interrupted"
	}
	h.event("battle", "end", key, map[string]any{"winner": winner, "match_time": sys.matchTime, "mode": sys.gameMode})
	if h.demoRunning {
		h.demoRunning = false
		h.demoReturning = true
		h.event("battle", "demo", "demo-end", map[string]any{"mode": "demo"})
	}
	if winner >= 0 {
		if winner == 0 {
			winner = -1
		}
		h.event("battle", "end", "match-complete", map[string]any{"winner": winner, "wins": sys.wins})
	}
	h.battleStarted = false
	h.ticks["battle"] = tick
}

func headlessFinish() int {
	h := referenceHeadless
	if h == nil {
		return 0
	}
	// A quick match normally exits directly after writing its public result.
	if h.scenario.Entry == "game" && h.scenario.Stop == nil && h.matchResult && !h.stopRequested {
		h.trace.Completion = "complete"
	}
	f, err := os.OpenFile(h.output, os.O_WRONLY|os.O_CREATE|os.O_EXCL, 0644)
	if err != nil {
		headlessAbort(err.Error())
	}
	encodeErr, closeErr := json.NewEncoder(f).Encode(&h.trace), f.Close()
	if encodeErr != nil {
		headlessAbort(encodeErr.Error())
	}
	if closeErr != nil {
		headlessAbort(closeErr.Error())
	}
	if h.trace.Completion != "complete" {
		return 2
	}
	return 0
}
