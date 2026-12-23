using System.Buffers.Binary;
using System.Text;
using ScriptDeepView.Core.Detection;
using ScriptDeepView.Core.Discovery;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Core.Vintage;
using ScriptDeepView.Application;
using ScriptDeepView.Storage;
using L = ScriptDeepView.Core.Model.ScriptLanguage;

namespace ScriptDeepView.Tests;

public class TokenizedBasicTests
{
    /// <summary>Assemble un programme binaire : chaque ligne donne l'adresse de la suivante.</summary>
    internal static byte[] Program(byte[] header, int origin, params (int Number, byte[] Code)[] lines)
    {
        var output = new List<byte>(header);
        var address = origin;
        foreach (var (number, code) in lines)
        {
            address += code.Length + 5;
            var head = new byte[4];
            BinaryPrimitives.WriteUInt16LittleEndian(head, (ushort)address);
            BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(2), (ushort)number);
            output.AddRange(head);
            output.AddRange(code);
            output.Add(0);
        }

        output.AddRange([0, 0]);
        return [.. output];
    }

    internal static byte[] Code(params object[] parts) =>
        [.. parts.SelectMany(p => p is string s ? Encoding.Latin1.GetBytes(s) : [Convert.ToByte(p, System.Globalization.CultureInfo.InvariantCulture)])];

    internal static byte[] Msx(params (int, byte[])[] lines) => Program([0xFF], 0x8001, lines);

    internal static byte[] Gw(params (int, byte[])[] lines) => Program([0xFF], 0x126E, lines);

    internal static byte[] C64(params (int, byte[])[] lines) => Program([0x01, 0x08], 0x0801, lines);

    private static (string? Text, BasicDialect Dialect) Decode(byte[] data)
    {
        var text = TokenizedBasic.TryDecode(data, out var dialect);
        return (text, dialect);
    }

    [Fact]
    public void Decodes_msx_program_with_its_constants()
    {
        var (text, dialect) = Decode(Msx(
            (10, Code(0xC5, " ", 0x16, ":", 0xC6, " ", 0x0C, 0x00, 0x18, ",", 0x0F, 65)),
            (20, Code("A", 0xEF, 0x1D, 0x41, 0x15, 0x00, 0x00, ":B", 0xEF, 0x1C, 0x00, 0x01)),
            (30, Code(0x8B, "A", 0xEE, 0x11, 0xDA, 0x0E, 10, 0, ":", 0xA1, 0x89, 0x0E, 20, 0)),
            (40, Code(":", 0x8F, 0xE6, " fin"))));
        Assert.Equal(BasicDialect.Msx, dialect);
        Assert.Equal("10 SCREEN 5:VPOKE &H1800,65\n20 A=1.5:B=256\n30 IF A>0 THEN 10 ELSE GOTO 20\n40 ' fin\n", text);
    }

    [Fact]
    public void Decodes_gwbasic_program()
    {
        var (text, dialect) = Decode(Gw(
            (10, Code(0xC0, ":", 0xFE, 0x9A, " ", "\"DIR\"")),
            (20, Code(0xB1, 0xE9, " A", 0xE8, 0x1B, ":", 0x91, 0xFF, 0x96, "(", 0x0F, 219, ")", ":", 0xB2)),
            (30, Code("X", 0xE7, 0x1D, 0x00, 0x00, 0x40, 0x81)), // 1,5 : contient des octets nuls
            (40, Code(0x84, " ", "caf", 0x82, ":", 0x81))));
        Assert.Equal(BasicDialect.GwBasic, dialect);
        Assert.Equal("10 CLS:SHELL \"DIR\"\n20 WHILE A<10:PRINT CHR$(219):WEND\n30 X=1.5\n40 DATA café:END\n", text);
    }

    [Fact]
    public void Decodes_commodore_64_program_and_separates_glued_keywords()
    {
        var (text, dialect) = Decode(C64(
            (10, Code(0x99, "\"", 0x93, "HELLO\"")),
            (20, Code(0x81, "I", 0xB2, "1", 0xA4, "10", ":", 0x97, "53280,I:", 0x82)),
            (30, Code(0x9E, "2064"))));
        Assert.Equal(BasicDialect.Commodore64, dialect);
        Assert.Equal("10 PRINT\"{clear}HELLO\"\n20 FOR I=1 TO 10:POKE 53280,I:NEXT\n30 SYS 2064\n", text);
    }

    [Fact]
    public void Keeps_the_basic_loader_of_a_machine_code_program()
    {
        byte[] data = [.. C64((10, Code(0x9E, "2061"))), 0xA9, 0x00, 0x8D, 0x20, 0xD0, 0x60];
        Assert.Equal("10 SYS 2061\n", Decode(data).Text);
    }

    [Fact]
    public void Decodes_gwbasic_protected_program()
    {
        // « 10 REM A » enregistré avec SAVE "…",P par PC-BASIC.
        var plain = Gw((10, Code(0x8F, " A")));
        byte[] key13 = [0xA9, 0x84, 0x8D, 0xCD, 0x75, 0x83, 0x43, 0x63, 0x24, 0x83, 0x19, 0xF7, 0x9A];
        byte[] key11 = [0x1E, 0x1D, 0xC4, 0x77, 0x26, 0x97, 0xE0, 0x74, 0x59, 0x88, 0x7C];
        var data = plain.Skip(1).Select((b, i) => (byte)((((b - (13 - (i % 13))) & 0xFF) ^ key13[i % 13] ^ key11[i % 11]) + 11 - (i % 11))).Prepend((byte)0xFE).ToArray();
        Assert.Equal(("10 REM A\n", BasicDialect.GwBasic), Decode(data));
    }

    [Fact]
    public void Rejects_other_binary_files()
    {
        Assert.Null(Decode([0xFE, 0x00, 0xC0, 0xFF, 0xC0, 0x00, 0xC0, 0x3E, 0x01, 0xC9]).Text); // BSAVE du MSX
        Assert.Null(Decode([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("10 PRINT 1\r\n20 END\r\n")]).Text); // texte UTF-16
        Assert.Null(Decode([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01]).Text); // JPEG
        Assert.Null(Decode([0x01, 0x08, 0xA9, 0x00, 0x8D, 0x20, 0xD0, 0x60, 0x00, 0x00]).Text); // code machine
    }

    [Fact]
    public void Never_fails_on_damaged_files()
    {
        var random = new Random(12);
        byte[][] samples =
        [
            Msx((10, Code(0x8B, "A", 0xEF, 0x1F, 0x41, 1, 2, 3, 4, 5, 6, 7)), (20, Code(0xFF, 0x96, "(", 0x0F, 65, ")"))),
            Gw((10, Code(0xFE, 0x9A, " A$")), (20, Code(0x91, 0x0C, 1, 2))),
            C64((10, Code(0x99, "\"A\"")), (20, Code(0x8F, " X"))),
        ];
        foreach (var sample in samples)
        {
            for (var length = 0; length < sample.Length; length++)
            {
                _ = Decode(sample[..length]);
            }

            for (var i = 0; i < 3000; i++)
            {
                var copy = (byte[])sample.Clone();
                copy[random.Next(1, copy.Length)] = (byte)random.Next(256);
                copy[random.Next(1, copy.Length)] = (byte)random.Next(256);
                _ = Decode(copy);
            }
        }
    }
}

public class VintageDetectionTests
{
    private readonly LanguageDetector _detector = new();
    private readonly VersionDetector _versions = new();

    [Theory]
    [InlineData("mod.bas", "Attribute VB_Name = \"Module1\"\nSub A()\nEnd Sub", L.Unknown)]
    [InlineData("mod.bas", "Option Explicit\nPublic Sub A()\nEnd Sub", L.Unknown)]
    [InlineData("app.prg", "USE clients\nSEEK cNom\n? nom", L.Unknown)]
    [InlineData("cle.asc", "-----BEGIN PGP PUBLIC KEY BLOCK-----\n\nmQENBF", L.Unknown)]
    [InlineData("jeu.asc", "10 SCREEN 2\n20 PRINT 1\n30 GOTO 30\n", L.Basic)]
    [InlineData("site.pp", "package { 'nginx':\n  ensure => installed,\n}", L.Unknown)]
    [InlineData("outil.pp", "program outil;\nbegin\nend.", L.Pascal)]
    [InlineData("page.inc", "<?php function a() { return 1; }", L.Unknown)]
    [InlineData("types.inc", "{$ifdef FPC}\nprocedure A; external;\n{$endif}", L.Pascal)]
    [InlineData("a.asm", "debut:\n    mov ax, 0B800h\n    mov es, ax\n    int 21h\n", L.AsmX86)]
    [InlineData("a.s", "main:\n\tpushl %ebp\n\tmovl %esp, %ebp\n\tret\n", L.AsmX86)]
    [InlineData("a.asm", "    org 100h\n    ld hl,texte\n    call 5\n    djnz boucle\n    ret\n", L.AsmZ80)]
    [InlineData("a.s", "start\tmove.l\t4.w,a6\n\tlea\tgfx(pc),a1\n\tmoveq\t#0,d0\n\trts\n", L.Asm68000)]
    [InlineData("a.asm", "    lda #$00\n    sta $d020\n    ldx #$ff\n    inx\n    rts\n", L.Unknown)]
    [InlineData("a.s", "main:\n    stp x29, x30, [sp, #-16]!\n    mov x0, #1\n    bl puts\n    ret\n", L.Unknown)]
    [InlineData("a.s", "main:\n    addi sp, sp, -16\n    lw a0, 0(sp)\n    jal ra, f\n", L.Unknown)]
    public void Shared_extensions_are_decided_by_content(string path, string content, L expected) =>
        Assert.Equal(expected, _detector.Detect(path, content).Language);

    [Theory]
    [InlineData("10 DEF SEG=&HB800\n20 SHELL\n", "GW-BASIC")]
    [InlineData("10 SCREEN 2:VPOKE 6144,1\n20 PUT SPRITE 0,(10,10),8,0\n", "MSX BASIC")]
    [InlineData("10 SCREEN 5:SET PAGE 0,1\n20 COPY (0,0)-(9,9),1 TO (0,0),0\n", "MSX2 BASIC")]
    [InlineData("10 POKE 53280,0:PRINT CHR$(147)\n20 GET A$:IF A$=\"\" THEN 20\n", "Commodore 64 BASIC V2")]
    [InlineData("LIBRARY \"graphics.library\"\nWINDOW 2,\"Demo\",(0,0)-(300,100),15\nON MENU GOSUB choix\n", "AmigaBASIC")]
    [InlineData("DECLARE SUB Trace (x!)\nSELECT CASE k$\nEND SELECT\n", "QBasic / QuickBASIC")]
    [InlineData("10 PRINT \"BONJOUR\"\n20 GOTO 10\n", null)]
    public void Recognises_basic_dialects(string code, string? expected) =>
        Assert.Equal(expected, _versions.Detect(L.Basic, code)?.Version);

    [Theory]
    [InlineData(L.Pascal, "program t(input, output);\nbegin end.", "Pascal standard")]
    [InlineData(L.Pascal, "uses Crt, Graph;", "Turbo Pascal 4+")]
    [InlineData(L.Pascal, "type TJeu = object\nend;", "Turbo Pascal 5.5+")]
    [InlineData(L.Pascal, "uses SysUtils, Classes;", "Delphi / Object Pascal")]
    [InlineData(L.Pascal, "{$mode objfpc}\nuses SysUtils;", "Free Pascal")]
    [InlineData(L.AsmX86, "    mov ax, 4C00h\n    int 21h", "8086+ (16 bits)")]
    [InlineData(L.AsmX86, "    mov eax, 1", "80386+ (32 bits)")]
    [InlineData(L.AsmX86, "    mov rax, 60\n    syscall", "x86-64 (64 bits)")]
    [InlineData(L.AsmZ80, "    call CHPUT", "Z80 (MSX)")]
    [InlineData(L.AsmZ80, "    ld a,1", "Z80")]
    [InlineData(L.Asm68000, "    move.w #$20,$dff096", "68000 (Amiga)")]
    [InlineData(L.Asm68000, "    bfextu d0{0:4},d1", "68020+")]
    [InlineData(L.Logo, "POUR CARRE :N\nREPETE 4 [AV :N TD 90]\nFIN", "Logo (français)")]
    public void Recognises_variants(L language, string code, string expected) =>
        Assert.Equal(expected, _versions.Detect(language, code)?.Version);

    [Fact]
    public void Dos_accents_and_end_of_file_mark_are_understood()
    {
        byte[] dos = [.. "10 PRINT \""u8, 0x82, 0x85, .. "\"\r\n"u8, 0x1A, 0x1A];
        Assert.Equal("10 PRINT \"éà\"\r\n", TextDecoder.Decode(dos, "a.BAS")?.Text);
        byte[] amiga = [.. "PRINT \""u8, 0xE9, 0xE0, .. "\"\n"u8];
        Assert.Equal("PRINT \"éà\"\n", TextDecoder.Decode(amiga, "a.bas")?.Text);
        byte[] utf8 = [.. "PRINT \"é\"\n"u8];
        Assert.Equal("PRINT \"é\"\n", TextDecoder.Decode(utf8, "a.bas")?.Text);
    }

    [Fact]
    public void Only_period_programs_get_the_vintage_instruction()
    {
        Assert.True(VintagePrograms.IsVintage("Basic", null));
        Assert.True(VintagePrograms.IsVintage("Pascal", "Turbo Pascal 7"));
        Assert.False(VintagePrograms.IsVintage("Pascal", "Free Pascal"));
        Assert.False(VintagePrograms.IsVintage("AsmX86", "x86-64 (64 bits)"));
        Assert.False(VintagePrograms.IsVintage("Python", "2.x"));
    }

    [Fact]
    public async Task Scan_decodes_binary_programs_and_reports_unreadable_ones()
    {
        using var dir = new TempDir();
        var ct = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(Path.Combine(dir.Path, "jeu.bas"), TokenizedBasicTests.Msx((10, TokenizedBasicTests.Code(0x89, " ", 0x0E, 99, 0)), (20, TokenizedBasicTests.Code(0x81))), ct);
        await File.WriteAllBytesAsync(Path.Combine(dir.Path, "JEU64"), TokenizedBasicTests.C64((10, TokenizedBasicTests.Code(0x9E, "2064"))), ct);
        await File.WriteAllBytesAsync(Path.Combine(dir.Path, "amiga.bas"), [0xF5, 0x00, 0x01, 0x00, 0x10, 0x00], ct);
        await using var store = await ScanStore.OpenAsync(dir.Combine("db/s.db"), ct);
        var service = new ScanService(new ScriptDeepView.Analyzers.StaticAnalyzer());
        var summary = await service.RunAsync(new ScanRequest(new DiscoveryOptions { Roots = [dir.Path] }), store, ct: ct);

        var issue = Assert.Single(summary.Issues);
        Assert.Equal(("BasicFormat", "AmigaBASIC"), (issue.Kind, issue.Detail));
        var files = (await store.GetFilesAsync(summary.ScanId, ct)).OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
        Assert.Equal([L.Basic, L.Basic], files.Select(f => f.Language));
        Assert.Equal(["Commodore 64 BASIC V2", "MSX BASIC"], files.Select(f => f.LanguageVersion));
        Assert.Contains(files[1].Findings, f => f.RuleId == "SDV-BAS-001" && f.Line == 1);
    }
}
