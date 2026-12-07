using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace DreamClubZeroKoreanPatcher
{
    internal sealed class SourceFile
    {
        public string file { get; set; }
        public int bytes { get; set; }
        public string sha256 { get; set; }
    }

    internal sealed class PatchManifest
    {
        public string format { get; set; }
        public uint titleId { get; set; }
        public SourceFile executable { get; set; }
        public SourceFile font { get; set; }
        public TextGroup[] groups { get; set; }
        public PatchStatistics stats { get; set; }
        public object[] skipped { get; set; }
    }

    internal sealed class PatchStatistics
    {
        public int translatedRecords { get; set; }
        public int untranslatedRecords { get; set; }
        public int protectedRecords { get; set; }
        public int glyphs { get; set; }
        public int uiFiles { get; set; }
        public int skippedRecords { get; set; }
    }

    internal sealed class TextGroup : SourceFileBase
    {
        public TextEntry[] entries { get; set; }
        public string[] copies { get; set; }
    }

    internal class SourceFileBase
    {
        public string file { get; set; }
        public int bytes { get; set; }
        public string sha256 { get; set; }
    }

    internal sealed class TextEntry
    {
        public string id { get; set; }
        public string asset { get; set; }
        public string kind { get; set; }
        public TextField[] fields { get; set; }
        public int lyricIndex { get; set; }
        public bool relocated { get; set; }
    }

    internal sealed class TextField
    {
        public int offset { get; set; }
        public int bytes { get; set; }
        public string encoding { get; set; }
    }

    internal sealed class TranslationRow
    {
        public string id { get; set; }
        public string translation { get; set; }
    }

    internal sealed class GlyphManifest { public Glyph[] mappings { get; set; } }
    internal sealed class Glyph
    {
        public string character { get; set; }
        public int lead { get; set; }
        public int trail { get; set; }
    }

    internal sealed class UiBundle
    {
        public string format { get; set; }
        public UiFile[] files { get; set; }
    }

    internal sealed class UiFile : SourceFileBase
    {
        public string patchedSha256 { get; set; }
        public UiChange[] changes { get; set; }
    }

    internal sealed class UiChange
    {
        public int offset { get; set; }
        public string data { get; set; }
    }

    internal sealed class RuntimeMetadataBuilder
    {
        internal const uint ZeroTitleId = 0x445007F6;
        internal readonly PatchManifest Manifest;
        internal readonly UiBundle Ui;
        internal readonly Dictionary<string, string> Translations = new Dictionary<string, string>();
        internal readonly Dictionary<char, ushort> Glyphs = new Dictionary<char, ushort>();
        internal readonly string AssetsRoot;
        internal static readonly Encoding ShiftJis = Encoding.GetEncoding(932,
            EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        internal static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };

        internal RuntimeMetadataBuilder(string applicationRoot)
        {
            AssetsRoot = Path.Combine(applicationRoot, "Assets");
            Manifest = Json.Deserialize<PatchManifest>(File.ReadAllText(Path.Combine(AssetsRoot, "patch_manifest.json"), Encoding.UTF8));
            if (Manifest == null || Manifest.format != "dream-club-zero-patch-v1" || Manifest.titleId != ZeroTitleId ||
                Manifest.groups == null || Manifest.executable == null || Manifest.font == null || Manifest.stats == null)
                throw new InvalidDataException("드림클럽 제로용 패치 자료가 아닙니다.");
            using (FileStream file = File.OpenRead(Path.Combine(AssetsRoot, "ui_resources.dat")))
            using (GZipStream gzip = new GZipStream(file, CompressionMode.Decompress))
            using (StreamReader reader = new StreamReader(gzip, Encoding.UTF8))
                Ui = Json.Deserialize<UiBundle>(reader.ReadToEnd());
            if (Ui == null || Ui.format != "dream-club-zero-ui-v1" || Ui.files == null || Ui.files.Length != Manifest.stats.uiFiles)
                throw new InvalidDataException("제로 UI 패치 자료가 올바르지 않습니다.");
            GlyphManifest map = Json.Deserialize<GlyphManifest>(File.ReadAllText(Path.Combine(AssetsRoot, "glyph_map.json"), Encoding.UTF8));
            HashSet<ushort> codes = new HashSet<ushort>();
            int[] leads = { 0x81, 0x82, 0x83, 0x84, 0x87, 0x88, 0x89, 0x8A, 0x8B, 0x8C, 0x8D, 0x8E, 0x8F,
                0x90, 0x91, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9A, 0x9B, 0x9C, 0x9D, 0x9E, 0x9F,
                0xE0, 0xE1, 0xE2, 0xE3, 0xE4, 0xE5, 0xE6, 0xE7, 0xE8, 0xE9, 0xEA };
            if (map == null || map.mappings == null || map.mappings.Length != Manifest.stats.glyphs)
                throw new InvalidDataException("글꼴 매핑이 올바르지 않습니다.");
            foreach (Glyph glyph in map.mappings)
            {
                ushort code = (ushort)((glyph.lead << 8) | glyph.trail);
                if (glyph.character == null || glyph.character.Length != 1 || !leads.Contains(glyph.lead) ||
                    glyph.trail < 0x40 || glyph.trail > 0xFC || glyph.trail == 0x7F ||
                    Glyphs.ContainsKey(glyph.character[0]) || !codes.Add(code))
                    throw new InvalidDataException("중복되거나 잘못된 글꼴 코드입니다.");
                try { ShiftJis.GetString(new byte[] { (byte)glyph.lead, (byte)glyph.trail }); }
                catch (DecoderFallbackException) { throw new InvalidDataException("게임에서 표시할 수 없는 글꼴 코드입니다."); }
                Glyphs.Add(glyph.character[0], code);
            }
            HashSet<string> loadedAssets = new HashSet<string>();
            HashSet<string> entryIds = new HashSet<string>();
            HashSet<string> groupFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (TextGroup group in Manifest.groups)
            {
                if (!groupFiles.Add(group.file) || group.entries == null)
                    throw new InvalidDataException("패치 대상 파일이 중복되었습니다.");
                foreach (TextEntry entry in group.entries)
                {
                    if (!entryIds.Add(entry.id) || entry.fields == null || entry.fields.Length == 0)
                        throw new InvalidDataException("패치 항목이 중복되거나 비어 있습니다.");
                    if (loadedAssets.Add(entry.asset))
                    {
                        foreach (string line in File.ReadLines(SafePath(AssetsRoot, entry.asset), Encoding.UTF8))
                        {
                            if (String.IsNullOrWhiteSpace(line)) continue;
                            TranslationRow row = Json.Deserialize<TranslationRow>(line);
                            if (row == null || String.IsNullOrEmpty(row.id) || row.translation == null || Translations.ContainsKey(row.id))
                                throw new InvalidDataException("번역 자료에 중복되거나 잘못된 ID가 있습니다.");
                            Translations.Add(row.id, row.translation);
                        }
                    }
                    if (!Translations.ContainsKey(entry.id)) throw new InvalidDataException("번역을 찾지 못했습니다: " + entry.id);
                    foreach (TextField field in entry.fields)
                    {
                        CheckSpan(group.bytes, field.offset, field.bytes);
                        if (field.encoding != "cp932" && field.encoding != "utf-16-be")
                            throw new InvalidDataException("지원하지 않는 문자 인코딩입니다.");
                    }
                }
            }
            if (entryIds.Count != Manifest.stats.translatedRecords || !entryIds.SetEquals(Translations.Keys))
                throw new InvalidDataException("번역 자료와 패치 항목의 수가 다릅니다.");
        }

        internal void VerifyGame(string gameRoot)
        {
            if ((File.GetAttributes(gameRoot) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("연결된 게임 폴더는 지원하지 않습니다.");
            string executable = SafePath(gameRoot, "default.xex");
            if (TitleId(executable) != ZeroTitleId) throw new InvalidDataException("XBOX 360 드림클럽 제로 일본판이 아닙니다.");
            VerifyFile(executable, Manifest.executable.bytes, Manifest.executable.sha256);
            VerifyFile(SafePath(gameRoot, Manifest.font.file), Manifest.font.bytes, Manifest.font.sha256);
            foreach (TextGroup group in Manifest.groups.Where(group => group.file != "default.exe"))
            {
                VerifyFile(SafePath(gameRoot, group.file), group.bytes, group.sha256);
                if (group.copies != null) foreach (string copy in group.copies) VerifyFile(SafePath(gameRoot, copy), group.bytes, group.sha256);
            }
            foreach (UiFile file in Ui.files) VerifyFile(SafePath(gameRoot, file.file), file.bytes, file.sha256);
        }

        internal byte[] Encode(string text, string encoding)
        {
            if (text.IndexOf('\0') >= 0) throw new InvalidDataException("번역문에 NUL 문자가 있습니다.");
            if (encoding == "utf-16-be") return new UnicodeEncoding(true, false, true).GetBytes(text);
            List<byte> bytes = new List<byte>();
            foreach (char character in text)
            {
                ushort code;
                if (Glyphs.TryGetValue(character, out code)) { bytes.Add((byte)(code >> 8)); bytes.Add((byte)code); }
                else bytes.AddRange(ShiftJis.GetBytes(character.ToString()));
            }
            return bytes.ToArray();
        }

        internal static void VerifyFile(string path, int expectedBytes, string expectedHash)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("필수 원본 파일이 없습니다.", path);
            using (FileStream file = File.OpenRead(path))
            using (SHA256 sha = SHA256.Create())
                if (file.Length != expectedBytes || Hex(sha.ComputeHash(file)) != expectedHash)
                    throw new InvalidDataException("지원 원본과 다른 파일입니다 (이미 패치되었거나 다른 버전일 수 있습니다): " + Path.GetFileName(path));
        }

        internal static string Hash(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create()) return Hex(sha.ComputeHash(bytes));
        }

        private static string Hex(byte[] bytes) { return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant(); }

        internal static string SafePath(string root, string relative)
        {
            if (String.IsNullOrEmpty(relative) || Path.IsPathRooted(relative) || relative.IndexOf(':') >= 0 ||
                relative.Split('/', '\\').Any(part => part == ".." || part == "." || part.Length == 0))
                throw new InvalidDataException("허용되지 않는 파일 경로입니다.");
            string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(Path.Combine(prefix, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("파일 경로가 작업 폴더를 벗어납니다.");
            string current = full;
            while (current.Length >= prefix.Length)
            {
                if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("연결된 파일 또는 폴더는 지원하지 않습니다: " + current);
                current = Path.GetDirectoryName(current);
            }
            return full;
        }

        internal static void CheckSpan(int total, int offset, int length)
        {
            if (offset < 0 || length <= 0 || offset > total - length) throw new InvalidDataException("패치 범위가 파일 크기를 벗어납니다.");
        }

        internal static uint Be32(byte[] bytes, int offset)
        {
            CheckSpan(bytes.Length, offset, 4);
            return ((uint)bytes[offset] << 24) | ((uint)bytes[offset + 1] << 16) | ((uint)bytes[offset + 2] << 8) | bytes[offset + 3];
        }

        internal static void PutBe32(byte[] bytes, int offset, uint value)
        {
            CheckSpan(bytes.Length, offset, 4);
            bytes[offset] = (byte)(value >> 24); bytes[offset + 1] = (byte)(value >> 16);
            bytes[offset + 2] = (byte)(value >> 8); bytes[offset + 3] = (byte)value;
        }

        internal static uint TitleId(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            if (data.Length < 24 || Encoding.ASCII.GetString(data, 0, 4) != "XEX2") throw new InvalidDataException("XEX 헤더가 올바르지 않습니다.");
            uint count = Be32(data, 20);
            if (count > (data.Length - 24) / 8) throw new InvalidDataException("XEX 헤더가 잘렸습니다.");
            for (int i = 0; i < count; i++) if (Be32(data, 24 + i * 8) == 0x40006)
                return Be32(data, checked((int)Be32(data, 28 + i * 8) + 12));
            throw new InvalidDataException("XEX 게임 ID를 찾지 못했습니다.");
        }
    }
}
