package main

import (
	"encoding/json"
	"fmt"
	"os"
)

type dotStateOriginRow struct {
	Event     string `json:"event"`
	Player    int    `json:"player"`
	Role      string `json:"role,omitempty"`
	Requested string `json:"requested,omitempty"`
	Selected  string `json:"selected"`
	State     *int32 `json:"state,omitempty"`
	HadState  *bool  `json:"had_state,omitempty"`
	Outcome   string `json:"outcome,omitempty"`
}

func dotWriteStateOrigin(row dotStateOriginRow) {
	payload, err := json.Marshal(row)
	if err == nil {
		fmt.Printf("DOT_STATE_ORIGIN %s\n", payload)
	}
}

func dotStateFile(player int, role, requested, selected string, loadErr error) {
	if os.Getenv("IKEMEN_DOT_STATE_ORIGINS") != "1" {
		return
	}
	outcome := "accepted"
	if loadErr != nil {
		outcome = "rejected"
	}
	dotWriteStateOrigin(dotStateOriginRow{Event: "file", Player: player, Role: role,
		Requested: requested, Selected: selected, Outcome: outcome})
}

func dotStateApply(player int, selected string, state int32, states map[int32]StateBytecode) {
	if os.Getenv("IKEMEN_DOT_STATE_ORIGINS") != "1" {
		return
	}
	_, hadState := states[state]
	dotWriteStateOrigin(dotStateOriginRow{Event: "state-apply", Player: player,
		Selected: selected, State: &state, HadState: &hadState})
}
