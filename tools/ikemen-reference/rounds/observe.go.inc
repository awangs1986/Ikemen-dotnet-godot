
var observedRound int32

func observeRound(s *System) {
    players := [2]map[string]interface{}{}
    for i := range players {
        c := s.chars[i][0]
        players[i] = map[string]interface{}{"alive": c.alive(), "control": c.ctrl(),
            "hit_animation_type": c.ghv.animtype,
            "down_time": c.ghv.down_recovertime, "fall": c.ghv.fallflag, "fall_count": c.ghv.fallcount,
            "power": c.power, "velocity": c.vel, "over_ko": c.scf(SCF_over_ko), "over_alive": c.scf(SCF_over_alive),
            "victory_sound": c.soundVar(BytecodeInt(2), OC_ex2_soundvar_isplaying).ToB()}
    }
    data, err := json.Marshal(map[string]interface{}{"frame": len(observer.rows), "round": s.roundNo,
        "intro": s.intro, "finish": s.finishType, "winner": s.winTeam, "wins": s.wins, "draws": s.draws,
        "round_over": s.roundOver(), "match_over": s.matchOver(), "players": players})
    if err != nil { panic(err) }
    fmt.Printf("ROUND20 %s\n", data)
}
