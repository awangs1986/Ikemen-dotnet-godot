[Command]
name = "qcf_x"
command = D, DF, F+x
time = 9
buffer.time = 1

[Command]
name = "tap_a"
command = a
time = 1
buffer.time = 1

[Command]
name = "holdfwd"
command = /F
time = 1

[Command]
name = "holdback"
command = /B
time = 1

[Command]
name = "neutral_followup"
command = b
time = 1
buffer.time = 1
buffer.hitpause = 0

[Statedef -1]

[State -1, standing normal]
type = ChangeState
triggerall = Ctrl
trigger1 = Command = "tap_a"
value = 200

[State -1, neutral follow-up]
type = ChangeState
trigger1 = Ctrl && Command = "neutral_followup"
value = 210
