[Command]
name = "holdfwd"
command = /F
time = 1
buffer.time = 1

[Statedef -1]

[State -1, walk forward]
type = ChangeState
triggerall = RoundState = 2
trigger1 = StateNo = 0
trigger1 = Ctrl
trigger1 = command = "holdfwd"
value = 20

[State -1, stand]
type = ChangeState
trigger1 = StateNo = 20
trigger1 = command != "holdfwd"
value = 0
