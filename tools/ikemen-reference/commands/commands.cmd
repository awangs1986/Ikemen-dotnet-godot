; Controlled character command definitions for the original and port probes.
[Defaults]
command.time = 8
command.buffer.time = 3

[Command]
name = "button"
command = a

[Command]
name = "holdfwd"
command = /$F
buffer.time = 5

[Command]
name = "release"
command = ~a
buffer.time = 1

[Command]
name = "chord"
command = x+y
buffer.time = 2

[Command]
name = "motion"
command = D, DF, F, a
time = 4
buffer.time = 3

[Command]
name = "releaseMotion"
command = ~D, DF, F, a

[Command]
name = "charge"
command = ~3$B, F, a
buffer.time = 2

[Command]
name = "dash"
command = F, F
buffer.time = 2
