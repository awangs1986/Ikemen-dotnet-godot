
type cancelStart struct {
    State int32 `json:"state"`
    Time int32 `json:"state_time"`
    Hit int32 `json:"hit"`
    Guarded int32 `json:"guarded"`
    Pause int32 `json:"pause"`
    Facing float32 `json:"facing"`
    Active bool `json:"active"`
    Complete bool `json:"complete"`
}
var cancelStarts [2]cancelStart
var completedCancel [2]bool

func observeCancelCompletion(list *CommandList, name string) {
    if observer == nil || !observer.active || name != "qcf_x" { return }
    for i:=0; i<2; i++ {
        c := sys.chars[i][0]
        if len(c.cmd)>i && &c.cmd[i] == list { completedCancel[i] = true }
    }
}

func observeCancelStart(c *Char) {
    if observer == nil || !observer.active || c.playerNo < 0 || c.playerNo >= 2 ||
        sys.chars[c.playerNo][0] != c { return }
    i := c.playerNo
    // The two fixture root players execute their own states and command lists.
    cancelStarts[i] = cancelStart{c.ss.no, c.ss.time, c.moveHit(), c.moveGuarded(),
        c.hitPauseTime, c.facing, c.cmd[i].GetState("qcf_x"), completedCancel[i]}
    completedCancel[i] = false
}

func observeExtra(s *System) {
    row, err := json.Marshal(map[string]interface{}{"tick":s.tickCount, "players":cancelStarts})
    if err != nil { panic(err) }
    fmt.Println("CANCEL21 " + string(row))
}
