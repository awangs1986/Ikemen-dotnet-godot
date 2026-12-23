
func observeExtra(s *System) {
    players := make([]map[string]interface{}, 0, 2)
    for i := 0; i < 2; i++ {
        c := s.chars[i][0]
        players = append(players, map[string]interface{}{
            "ctrl":c.ctrl(), "guarding":c.scf(SCF_guard), "in_guard_dist":c.inguarddist,
            "gethit_guarded":c.ghv.guarded, "ctrl_time":c.ghv.ctrltime,
            "guard_count":c.guardCount, "guard_velocity": c.ghv.xvel,
        })
    }
    row, err := json.Marshal(map[string]interface{}{"tick":s.tickCount, "players":players})
    if err != nil { panic(err) }
    fmt.Println("GUARD19 " + string(row))
}
