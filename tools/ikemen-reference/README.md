# Ikemen GO reference tools

These files provide inputs and observation tools for comparing the port with the original engine. The [version lock](../../.scratch/ikemen-godot-port/upstream/baseline.lock.json) identifies the upstream source archive and release packages.

The [Reference Walker fixture](fixture/) is distributed under its [own MIT license](LICENSE.fixture.txt). Its character includes DEF, CMD, CNS, AIR and SFF data. Other fixtures can depend on separately obtained content. See [asset credits](../../docs/credits.md).

The Go observers and the Lua files used to drive the upstream engine are separate from the C# runtime. An observer can expose internal state but does not replace a check against the unmodified application.
