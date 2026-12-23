using System.Text.RegularExpressions;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Core.Vintage;

/// <summary>
/// Reconnaît le processeur visé par un source en assembleur : les extensions <c>.asm</c>, <c>.s</c> et <c>.inc</c> sont communes à tous.
/// </summary>
public static partial class AssemblyDialects
{
    private const int MaxLines = 3000;

    /// <summary>
    /// Langage du source, d'après les instructions et les registres de chaque ligne ; <see cref="ScriptLanguage.Unknown"/> si rien ne
    /// permet de conclure ou si le processeur (ARM, 6502, MIPS, RISC-V…) n'est pas pris en charge.
    /// </summary>
    public static ScriptLanguage DetectCpu(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        int x86 = 0, z80 = 0, m68k = 0, other = 0, seen = 0;
        foreach (var raw in content.AsSpan().EnumerateLines())
        {
            if (++seen > MaxLines)
            {
                break;
            }

            // Le commentaire de fin de ligne contient souvent des mots courants (« a », « and », « in »).
            var end = raw.IndexOf(';');
            var line = end >= 0 ? raw[..end] : raw;
            if (line.IsWhiteSpace() || line.Length > 400)
            {
                continue;
            }

            m68k += M68kLine().IsMatch(line) ? 1 : 0;
            z80 += Z80Line().IsMatch(line) ? 1 : 0;
            x86 += X86Line().IsMatch(line) ? 1 : 0;
            other += OtherCpuLine().IsMatch(line) ? 1 : 0;
        }

        var best = Math.Max(x86, Math.Max(z80, m68k));
        if (best == 0 || other >= best)
        {
            return ScriptLanguage.Unknown;
        }

        return best == m68k ? ScriptLanguage.Asm68000 : best == z80 ? ScriptLanguage.AsmZ80 : ScriptLanguage.AsmX86;
    }

    // Une étiquette facultative, puis l'instruction. Exemples : « boucle: ld a,(hl) », « start  move.l d0,d1 ».
    private const string Start = @"^(?:[\w.$@?]+:?)?\s+";

    [GeneratedRegex(Start + @"(?:(rep|repe|repne|repz|repnz|lock)\s+)?((mov|movzx|movsx|add|adc|sub|sbb|xor|and|or|cmp|test|push|pop|inc|dec|neg|not|shl|shr|sal|sar|rol|ror|lea|i?mul|i?div|xchg|out|in)[bwlq]?\s[^""']*?%?\b([er]?(ax|bx|cx|dx|si|di|bp|sp)|[abcd][hl]|[cdefgs]s|r(8|9|1[0-5])[dwb]?)\b|int\s+(0x)?[0-9a-f]+h?\s*$|(movs|stos|lods|scas|cmps)[bwdq]\s*$|(cli|sti|cld|iretq?|iretd|syscall|cpuid|pushad?|popad?|pushfq?|popfq?|cdq|cwd|cbw)\s*$|(jc|jnc|je|jne|jz|jnz|ja|jb|jae|jbe|jg|jl|jge|jle|jcxz|loop)\s+(short\s+|near\s+)?[\w.$@]+\s*$)|^\s*(\.model\s+\w+|\.[1-6]86p?\b|assume\s+cs:|bits\s+(16|32|64)\b|use(16|32)\b)", RegexOptions.IgnoreCase)]
    private static partial Regex X86Line();

    [GeneratedRegex(Start + @"(ld\s+(\(|\[|[abcdehlir]\s*,|hl|de|bc|sp|i[xy])|djnz\s|(ldir|lddr|ldi|ldd|cpir|cpdr|cpi|exx|otir|outi|inir|reti|retn|halt|di|ei|rlca|rrca|rla|rra|neg|cpl|scf|ccf|daa)\s*$|ex\s+(de|af|\(sp\))|jr\s|(push|pop)\s+(af|bc|de|hl|i[xy])\b|(inc|dec)\s+(\(|[abcdehl]\s*$|hl|de|bc|i[xy])|(set|res|bit)\s+[0-7]\s*,|(cp|sub|and|or|xor)\s+([abcdehl]\s*$|\((hl|i[xy]))|add\s+(a|hl|i[xy])\s*,|(adc|sbc)\s+(a|hl)\s*,|(in|out)\s+(a\s*,|\()|rst\s+[$#0-9]|im\s+[012]\s*$|(jp|call|ret)\s+(nz|z|nc|c|po|pe|p|m)\b|jp\s+\()", RegexOptions.IgnoreCase)]
    private static partial Regex Z80Line();

    [GeneratedRegex(Start + @"((move|movea|movem|add|adda|addi|addq|sub|suba|subi|subq|cmp|cmpa|cmpi|clr|tst|and|andi|or|ori|eor|eori|not|neg|ext|lsl|lsr|asl|asr|rol|ror|swap|mulu|muls|divu|divs)(\.[bwl])?\s+[^""]*(\b[da][0-7]\b|\(sp\)|-\(sp\))|(moveq|lea|pea|dbra|dbf|dbeq|dbne)(\.\w)?\s|(bsr|beq|bne|bra|bcc|bcs|bmi|bpl|bhi|bls|bge|blt|bgt|ble)\.[bswl]\s|trap\s+#|jsr\s+_LVO\w+\s*\(a6\))", RegexOptions.IgnoreCase)]
    private static partial Regex M68kLine();

    // 6502 et 65816, ARM, MIPS, RISC-V, PowerPC, AVR, 6809.
    [GeneratedRegex(Start + @"((lda|ldx|ldy|cmp|cpx|cpy|adc|sbc|ora|eor)\s*#|(sta|stx|sty|lda|ldx|ldy)\s+[$\w(<>]|(inx|iny|dex|dey|tax|tay|txa|tya|pha|pla|clc|sec|sei|rti|rts)\s*$|(ldrb?|strb?|stp|ldp|ldmfd|stmfd|ldmia|stmia|bl|blx|bx|cbz|cbnz|movs?|mvn|adds?|subs?|bic|orr|cmp|tst|svc|adrp?)\s+(#|\{?\s*([xw]\d+|r\d+|sp|lr|pc|ip)\s*[!,}\]]?.*(\b([xwv]\d+|r[0-7]|lr|pc)\b|#\d))|[a-z.]+\s+\$?(zero|ra|t[0-9]|s[0-9]|v[01]|a[0-7]|x\d+)\s*,\s*(-?\d+\(|\$?(zero|t[0-9]|s[0-9]|x\d+)\b)|(li|lw|sw|addiu|jalr?|mflr|mtlr|stw|lwz|blr|ldi\s+r\d+\s*,|rjmp|rcall|sbi|cbi|ldd\s+#)\s)", RegexOptions.IgnoreCase)]
    private static partial Regex OtherCpuLine();

    /// <summary>Variante du processeur, déduite des registres et des instructions utilisés.</summary>
    public static LanguageVersion? ToVersion(ScriptLanguage language, string content) => language switch
    {
        ScriptLanguage.AsmX86 => First(content, (X64(), "x86-64 (64 bits)"), (X86Protected(), "80386+ (32 bits)")) ?? new LanguageVersion("8086+ (16 bits)", "registres 16 bits"),
        ScriptLanguage.AsmZ80 => First(content, (GameBoy(), "Game Boy (SM83)"), (Z180(), "Z180 / R800"), (MsxBios(), "Z80 (MSX)"), (CpM(), "Z80 (CP/M)")) ?? new LanguageVersion("Z80", "instructions Z80"),
        ScriptLanguage.Asm68000 => First(content, (M68020(), "68020+"), (M68010(), "68010+"), (AmigaHardware(), "68000 (Amiga)")) ?? new LanguageVersion("68000", "instructions 68000"),
        _ => null,
    };

    private static LanguageVersion? First(string content, params ReadOnlySpan<(Regex Pattern, string Version)> candidates)
    {
        foreach (var (pattern, version) in candidates)
        {
            var match = pattern.Match(content);
            if (match.Success)
            {
                return new LanguageVersion(version, string.Join(' ', match.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
            }
        }

        return null;
    }

    [GeneratedRegex(@"^[^;\n]*?\b(r(ax|bx|cx|dx|si|di|bp|sp)|r(8|9|1[0-5])[dwb]?|syscall|bits\s+64)\b", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex X64();

    [GeneratedRegex(@"^[^;\n]*?\b(e(ax|bx|cx|dx|si|di|bp|sp)|bits\s+32|use32)\b|^\s*\.[3-6]86", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex X86Protected();

    [GeneratedRegex(@"^[^;\n]*?(\bldh\s|\[hl[+\-i d]\]|\[\$ff[0-9a-f]{2}\])", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex GameBoy();

    [GeneratedRegex(@"^[^;\n]*?\b(mult|mulub|muluw|tstio|otimr?|in0|out0)\s", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex Z180();

    [GeneratedRegex(@"\b(CHPUT|CHGET|CHGMOD|ENASLT|LDIRVM|WRTVDP|RDSLT|CALSLT|FILVRM|BIOS_\w+|HTIMI|H\.TIMI|GTSTCK|SNSMAT)\b|^\s*d(b|efb|efm)\s+[""']AB[""']|\bout\s*\(\s*(0?9[89]h|[#$]9[89]|0x9[89])\s*\)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex MsxBios();

    [GeneratedRegex(@"^\s*org\s+0?100h|\bcall\s+(0?0005h?|5|BDOS)\b", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex CpM();

    [GeneratedRegex(@"^[^;*\n]*?(\b(extb\.l|bf(extu|exts|ins|clr|set|tst|ffo|chg)|div[us]l?\.l|mul[us]\.l|cas2?\.[bwl]|callm|rtm|pack|unpk)\s|\.[wl]\*[248])", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex M68020();

    [GeneratedRegex(@"^[^;*\n]*?\b(movec|moves|rtd|bkpt)\b", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex M68010();

    [GeneratedRegex(@"_LVO\w+|\$dff[0-9a-f]{3}\b|\bgraphics\.library|\bdos\.library|\b(SysBase|ExecBase|DMACON|BPLCON0|INTENA)\b", RegexOptions.IgnoreCase)]
    private static partial Regex AmigaHardware();
}
