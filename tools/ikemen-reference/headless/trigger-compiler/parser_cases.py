"""Compile one expression on one source line. Only the neutral Walker ever runs."""
SEEDS = {
    "redirect": ("(Enemy, ID)", "(Enemy, (ID))", "(Enemy, (1 / ID))", "(Enemy, (3 % ID))",
                 "(Enemy, (Ln(ID)))", "(Enemy, -ID)", "(Enemy, !Alive)"),
    "debug": ("DeBuGmOdE(ACcel)", "DebugMode()", "DebugMode", "DebugMode(noSuchOption)",
              "DebugMode(accel,1)", "DebugMode(roundreset)", "DebugMode(wireframedisplay)"),
    "author": ('Command = "holdfwd"', 'Command = ""', 'Command = "missing"',
               'SelfCommand = "missing"', '(Enemy, Command = "holdfwd")',
               '(Enemy, SelfCommand = "missing")', '(Helper(44), Command = "missing")'),
    "operand": ("Cond(Alive, 1, 0)", "Ln()", "Log(ID)", "IfElse(ID, 1)", "Cond(ID, 1, 2, 3)",
                "1 / (ID - ID)", "(Helper(44), ID)"),
}
CASES = tuple("-".join((kind, lang, version, setting)) for kind in SEEDS for lang in ("cns", "zss")
              for version in ("legacy", "ikemen") for setting in ("default", "strict"))
ARMS = ("positive", "empty", "alt", "mixed", "other", "extra", "tail", "sentinel")


def jobs():
    for case in CASES:
        kind, lang, version, setting = case.split("-")
        values = SEEDS[kind]
        for arm, expr in zip(ARMS, (*values, values[0]), strict=True):
            if lang == "cns":
                script = ('[Statedef -4]\n[State -4, trigger]\ntype = PrintToConsole\n'
                          'trigger1 = 1\ntext = "[r22] %v"\nparams = ' + expr + '\n')
            else:
                script = ('[Statedef -4]\nPrintToConsole {\ntext: "[r22] %v";\n'
                          'params: ' + expr + ';\n}\n')
            yield dict(Name=case+"-"+arm, Case=case, Kind=kind, Lang=lang, Version=version,
                       Mode=setting, Arm=arm, Expression=expr, Script=script)
