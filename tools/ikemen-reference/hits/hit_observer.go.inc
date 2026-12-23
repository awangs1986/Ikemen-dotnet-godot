
// Read the actual cached Clsn list and effective transforms used by clsnCheckSingle.
func capturedBoxes(c *Char, group int32) [][4]float32 {
    result := make([][4]float32, 0)
    for _, r := range c.getClsn(group) {
        sx, sy := c.clsnScale[0], c.clsnScale[1]
        facing := c.facing
        if sx < 0 { sx = -sx; facing = -facing }
        left, right := r[0], r[2]
        if facing < 0 { left, right = -right, -left }
        x := c.pos[0]*c.localscl + c.offsetX()*c.localscl
        y := c.pos[1]*c.localscl + c.offsetY()*c.localscl
        result = append(result, [4]float32{left*sx+x, r[1]*sy+y, right*sx+x, r[3]*sy+y})
    }
    return result
}

func observeContact(c, getter *Char) {
    if observer == nil || !observer.active { return }
    data, err := json.Marshal(map[string]interface{}{"tick": sys.tickCount, "attacker": c.playerNo+1,
        "target": getter.playerNo+1, "attack": capturedBoxes(c, 1), "hurt": capturedBoxes(getter, 2)})
    if err != nil { panic(err) }
    fmt.Println("HIT18_CONTACT " + string(data))
}

func observeHitMemory(s *System) {
    for i := 0; i < 2; i++ {
        c := s.chars[i][0]
        target := 0
        for _, id := range c.hitdefTargets {
            if other := s.playerID(id); other != nil { target = other.playerNo + 1 }
        }
        data, err := json.Marshal(map[string]interface{}{"tick": s.tickCount,"slot": i+1,
          "hit": c.moveHit(), "contact": c.moveContact(), "guarded":c.moveGuarded(),
          "hit_count": c.hitCount, "target_slot":target, "power":c.getPower(), "red_life":c.redLife,
          "dizzy_points":c.dizzyPoints, "guard_points":c.guardPoints, "slide":c.ghv.slidetime,
          "hit_velocity":[3]float32{c.ghv.xvel, c.ghv.yvel, c.ghv.zvel}, "hit_anim":c.ghv.animtype,
          "shake": c.ghv.hitshaketime, "hit_time": c.ghv.hittime, "pending_damage": c.ghv.damage,
          "attack": capturedBoxes(c, 1), "hurt": capturedBoxes(c, 2)})
        if err != nil { panic(err) }
        fmt.Println("HIT18_PLAYER " + string(data))
    }
}
