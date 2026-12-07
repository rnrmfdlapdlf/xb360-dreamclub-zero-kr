using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace DreamClubZeroKoreanPatcher
{
    internal sealed class PatchPipeline
    {
        private readonly string applicationRoot;
        private readonly Action<string> log;
        private readonly Action<int> progress;
        private readonly Action repackStarted;

        public PatchPipeline(string applicationRoot, Action<string> log, Action<int> progress, Action repackStarted)
        {
            this.applicationRoot = Path.GetFullPath(applicationRoot);
            this.log = log;
            this.progress = progress;
            this.repackStarted = repackStarted;
        }

        // 패치된 게임 폴더(staging) 경로를 돌려준다. outputIso가 null이면 ISO를 만들지 않는다.
        public string Run(string gameRoot, string xexTool, string outputIso, string workRoot,
            bool karaokeAlwaysApprove = false, bool karaokeNoScoreLoss = false)
        {
            if (outputIso != null && (File.Exists(outputIso) || Directory.Exists(outputIso)))
                throw new IOException("결과 ISO가 이미 있습니다: " + outputIso);
            string patchedRoot = Path.Combine(workRoot, "patched");
            BuildPatchFiles(gameRoot, xexTool, patchedRoot, Path.Combine(workRoot, "artifacts"),
                karaokeAlwaysApprove, karaokeNoScoreLoss);
            string stagingRoot = Path.Combine(workRoot, "staging");
            if (Directory.Exists(stagingRoot)) throw new IOException("스테이징 폴더가 이미 있습니다.");
            Log("번역된 파일로 게임 폴더를 준비합니다.");
            CopyGame(gameRoot, stagingRoot, patchedRoot);
            if (outputIso == null) return stagingRoot;

            if (repackStarted != null) repackStarted();
            Progress(88);
            string exiso = Path.Combine(applicationRoot, "Assets", "Tools", "exiso.exe");
            RunProcess(exiso, "-q -c " + Quote(stagingRoot) + " " + Quote(outputIso), workRoot, null);
            string listing = RunProcess(exiso, "-l " + Quote(outputIso), workRoot, null);
            if (listing.IndexOf("default.xex", StringComparison.OrdinalIgnoreCase) < 0 || new FileInfo(outputIso).Length == 0)
                throw new InvalidDataException("완성된 ISO에서 default.xex를 찾지 못했습니다.");
            Progress(100);
            Log("한국어 ISO 생성 완료: " + outputIso);
            return stagingRoot;
        }

        // Produces changed files for integration checks without rebuilding a disc.
        public void BuildPatchFiles(string gameRoot, string xexTool, string outputRoot, string artifactsRoot,
            bool karaokeAlwaysApprove = false, bool karaokeNoScoreLoss = false)
        {
            gameRoot = Path.GetFullPath(gameRoot).TrimEnd(Path.DirectorySeparatorChar);
            outputRoot = Path.GetFullPath(outputRoot).TrimEnd(Path.DirectorySeparatorChar);
            string sourcePrefix = gameRoot + Path.DirectorySeparatorChar;
            if (String.Equals(gameRoot, outputRoot, StringComparison.OrdinalIgnoreCase) ||
                outputRoot.StartsWith(sourcePrefix, StringComparison.OrdinalIgnoreCase))
                throw new IOException("결과 폴더는 원본 게임 폴더 밖에 지정해 주십시오.");
            if (Directory.Exists(outputRoot) || File.Exists(outputRoot)) throw new IOException("결과 폴더가 이미 있습니다: " + outputRoot);
            RuntimeMetadataBuilder metadata = new RuntimeMetadataBuilder(applicationRoot);
            Log("제로 원본 파일과 번역 자료를 검증합니다.");
            metadata.VerifyGame(gameRoot);
            Progress(48);
            Directory.CreateDirectory(outputRoot);
            Directory.CreateDirectory(artifactsRoot);
            List<string> changedFiles = new List<string>();
            int index = 0;
            foreach (TextGroup group in metadata.Manifest.groups)
            {
                string source;
                if (group.file == "default.exe")
                {
                    source = Path.Combine(artifactsRoot, "default.exe");
                    RunProcess(xexTool, "-b " + Quote(source) + " " + Quote(Path.Combine(gameRoot, "default.xex")), artifactsRoot, Log);
                }
                else source = RuntimeMetadataBuilder.SafePath(gameRoot, group.file);
                RuntimeMetadataBuilder.VerifyFile(source, group.bytes, group.sha256);
                byte[] data = File.ReadAllBytes(source);
                if (group.entries.All(entry => entry.kind == "lyric")) data = RebuildLyrics(data, group, metadata);
                else ApplyFixedFields(data, group, metadata);
                if (group.file == "default.exe")
                {
                    data = ExecutableTextPatcher.Apply(File.ReadAllBytes(source), data, group, metadata,
                        Path.Combine(artifactsRoot, "executable_text_report.json"));
                    data = MainMenuAnimationPatcher.Apply(File.ReadAllBytes(source), data,
                        Path.Combine(artifactsRoot, "main_menu_animation_report.json"));
                    KaraokeCheatPatcher.Apply(File.ReadAllBytes(source), data, karaokeAlwaysApprove,
                        karaokeNoScoreLoss, Path.Combine(artifactsRoot, "karaoke_cheat_report.json"));
                    if (karaokeAlwaysApprove) Log("가라오케 항상 승인 치트를 적용했습니다.");
                    if (karaokeNoScoreLoss) Log("가라오케 일치율 감소 방지 치트를 적용했습니다.");
                    string flat = Path.Combine(artifactsRoot, "default_patched.exe");
                    File.WriteAllBytes(flat, data);
                    RebuildExecutable(Path.Combine(gameRoot, "default.xex"), File.ReadAllBytes(source), data, xexTool,
                        Path.Combine(outputRoot, "default.xex"), artifactsRoot);
                    changedFiles.Add("default.xex");
                }
                else
                {
                    WriteOutput(outputRoot, group.file, data);
                    changedFiles.Add(group.file);
                    if (group.copies != null) foreach (string copy in group.copies)
                    {
                        WriteOutput(outputRoot, copy, data);
                        changedFiles.Add(copy);
                    }
                }
                index++;
                Progress(49 + index * 20 / Math.Max(1, metadata.Manifest.groups.Length));
                Log(group.file + ": " + group.entries.Length + "개 번역 적용");
            }

            Log("제로의 한글 글꼴을 생성합니다 (Regular).");
            string fontFile = metadata.Manifest.font.file;
            Rendering.Program.Apply(RuntimeMetadataBuilder.SafePath(gameRoot, fontFile),
                RuntimeMetadataBuilder.SafePath(outputRoot, fontFile),
                Path.Combine(applicationRoot, "Assets", "Fonts", "title_Medium.ttf"),
                Path.Combine(metadata.AssetsRoot, "glyph_map.json"), Path.Combine(artifactsRoot, "font00_glyph_preview.png"));
            changedFiles.Add(fontFile);
            Progress(77);
            foreach (UiFile file in metadata.Ui.files)
            {
                if (changedFiles.Contains(file.file, StringComparer.OrdinalIgnoreCase))
                    throw new InvalidDataException("UI와 텍스트 대상 파일이 겹칩니다: " + file.file);
                byte[] data = File.ReadAllBytes(RuntimeMetadataBuilder.SafePath(gameRoot, file.file));
                int previousEnd = 0;
                foreach (UiChange change in file.changes)
                {
                    byte[] replacement = Convert.FromBase64String(change.data);
                    RuntimeMetadataBuilder.CheckSpan(data.Length, change.offset, replacement.Length);
                    if (change.offset < previousEnd) throw new InvalidDataException("UI 패치 범위가 겹칩니다.");
                    Buffer.BlockCopy(replacement, 0, data, change.offset, replacement.Length);
                    previousEnd = change.offset + replacement.Length;
                }
                if (RuntimeMetadataBuilder.Hash(data) != file.patchedSha256) throw new InvalidDataException("UI 결과 해시가 다릅니다: " + file.file);
                if (file.file == "title_tex.xpr")
                {
                    TitleInfoPatcher.Apply(data, Path.Combine(applicationRoot, "Assets", "Fonts", "title_Medium.ttf"),
                        Path.Combine(artifactsRoot, "title_patch_info.png"));
                }
                WriteOutput(outputRoot, file.file, data);
                changedFiles.Add(file.file);
            }
            Progress(84);
            File.WriteAllText(Path.Combine(artifactsRoot, "patch_report.json"), RuntimeMetadataBuilder.Json.Serialize(new
            {
                format = "dream-club-zero-patch-report-v1",
                titleId = "445007F6",
                translatedRecords = metadata.Manifest.stats.translatedRecords,
                untranslatedRecords = metadata.Manifest.stats.untranslatedRecords,
                skippedRecords = metadata.Manifest.stats.skippedRecords,
                skipped = metadata.Manifest.skipped,
                protectedRecords = metadata.Manifest.stats.protectedRecords,
                glyphs = metadata.Manifest.stats.glyphs,
                uiFiles = metadata.Ui.files.Length,
                changedFiles = changedFiles.ToArray(),
                fontWeight = "Regular",
                titlePatchVersion = TitleInfoPatcher.PatchVersion,
                titlePatchAuthor = "Gideon",
                karaokeAlwaysApprove = karaokeAlwaysApprove,
                karaokeNoScoreLoss = karaokeNoScoreLoss,
                gameRuntimeVerified = false
            }), new UTF8Encoding(false));
            Log("패치 파일 검증 완료: 텍스트 " + metadata.Manifest.stats.translatedRecords + "개,UI 리소스 " + metadata.Ui.files.Length + "개");
            if (metadata.Manifest.stats.skippedRecords > 0)
                Log("문자열 칸 크기를 넘어 원문을 보존한 항목: " + metadata.Manifest.stats.skippedRecords + "개");
        }

        private static void ApplyFixedFields(byte[] data, TextGroup group, RuntimeMetadataBuilder metadata)
        {
            List<Tuple<int, int>> spans = new List<Tuple<int, int>>();
            foreach (TextEntry entry in group.entries)
            {
                if (entry.relocated) continue;
                string translation = metadata.Translations[entry.id];
                string[] lines = entry.kind == "dialogue" ? translation.Split('\n') : new[] { translation };
                if (lines.Length != entry.fields.Length) throw new InvalidDataException("번역 줄 수가 다릅니다: " + entry.id);
                if (entry.kind == "choice" && translation.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                    throw new InvalidDataException("선택지는 한 줄이어야 합니다: " + entry.id);
                for (int i = 0; i < lines.Length; i++)
                {
                    TextField field = entry.fields[i];
                    RuntimeMetadataBuilder.CheckSpan(data.Length, field.offset, field.bytes);
                    byte[] bytes = metadata.Encode(lines[i], field.encoding);
                    int terminator = field.encoding == "utf-16-be" ? 2 : 1;
                    if (bytes.Length + terminator > field.bytes) throw new InvalidDataException("번역문이 문자열 칸을 넘습니다: " + entry.id);
                    Array.Clear(data, field.offset, field.bytes);
                    Buffer.BlockCopy(bytes, 0, data, field.offset, bytes.Length);
                    spans.Add(Tuple.Create(field.offset, field.offset + field.bytes));
                }
            }
            int end = 0;
            foreach (Tuple<int, int> span in spans.OrderBy(span => span.Item1))
            {
                if (span.Item1 < end) throw new InvalidDataException("텍스트 패치 범위가 겹칩니다.");
                end = span.Item2;
            }
        }

        private static byte[] RebuildLyrics(byte[] original, TextGroup group, RuntimeMetadataBuilder metadata)
        {
            int sections = checked((int)RuntimeMetadataBuilder.Be32(original, 0));
            if (sections != 2 && sections != 3 && sections != 5) throw new InvalidDataException("가사 파일의 섹션 수가 다릅니다.");
            int start = checked((int)RuntimeMetadataBuilder.Be32(original, 12));
            int length = checked((int)RuntimeMetadataBuilder.Be32(original, 16));
            RuntimeMetadataBuilder.CheckSpan(original.Length, start, length);
            int count = checked((int)RuntimeMetadataBuilder.Be32(original, start + 264));
            if (count <= 0 || count >= 200) throw new InvalidDataException("가사 항목 수가 다릅니다.");
            int position = checked(start + 268 + count * 4);
            var entries = group.entries.ToDictionary(entry => entry.lyricIndex);
            if (entries.Keys.Any(key => key < 0 || key >= count)) throw new InvalidDataException("가사 인덱스가 범위를 벗어납니다.");
            byte[] lyrics;
            using (MemoryStream stream = new MemoryStream())
            {
                stream.Write(original, start, position - start);
                for (int i = 0; i < count; i++)
                {
                    int end = Array.IndexOf(original, (byte)0, position, start + length - position);
                    if (end < 0) throw new InvalidDataException("가사의 종료 문자가 없습니다.");
                    TextEntry entry;
                    byte[] text;
                    if (entries.TryGetValue(i, out entry))
                    {
                        if (entry.fields[0].offset != position) throw new InvalidDataException("가사 위치가 다릅니다.");
                        text = metadata.Encode(metadata.Translations[entry.id], "cp932");
                    }
                    else text = original.Skip(position).Take(end - position).ToArray();
                    if (text.Length > 127) throw new InvalidDataException("가사 127바이트 제한을 넘었습니다.");
                    stream.Write(text, 0, text.Length);
                    stream.WriteByte(0);
                    while ((stream.Position & 3) != 0) stream.WriteByte(0);
                    int next = (end + 4) & ~3;
                    if (next > start + length || original.Skip(end).Take(next - end).Any(value => value != 0))
                        throw new InvalidDataException("가사 정렬 영역이 올바르지 않습니다.");
                    position = next;
                }
                if (original.Skip(position).Take(start + length - position).Any(value => value != 0))
                    throw new InvalidDataException("가사 뒤에 미확인 데이터가 있습니다.");
                lyrics = stream.ToArray();
            }
            int difference = lyrics.Length - length;
            byte[] output = new byte[checked(original.Length + difference)];
            Buffer.BlockCopy(original, 0, output, 0, start);
            Buffer.BlockCopy(lyrics, 0, output, start, lyrics.Length);
            Buffer.BlockCopy(original, start + length, output, start + lyrics.Length, original.Length - start - length);
            RuntimeMetadataBuilder.PutBe32(output, 16, (uint)lyrics.Length);
            for (int i = 2; i < sections; i++)
            {
                int offset = checked((int)RuntimeMetadataBuilder.Be32(original, 4 + i * 8));
                if (offset < start + length) throw new InvalidDataException("가사 섹션이 겹칩니다.");
                RuntimeMetadataBuilder.PutBe32(output, 4 + i * 8, checked((uint)(offset + difference)));
            }
            return output;
        }

        private void RebuildExecutable(string sourceXex, byte[] originalFlat, byte[] flat, string xexTool, string outputXex, string workRoot)
        {
            string unencrypted = Path.Combine(workRoot, "default_unencrypted.xex");
            RunProcess(xexTool, "-c u -e u -o " + Quote(unencrypted) + " " + Quote(sourceXex), workRoot, Log);
            byte[] xex = File.ReadAllBytes(unencrypted);
            int header = checked((int)RuntimeMetadataBuilder.Be32(xex, 8));
            int count = checked((int)RuntimeMetadataBuilder.Be32(xex, 20));
            int format = -1;
            for (int i = 0; i < count; i++) if (RuntimeMetadataBuilder.Be32(xex, 24 + i * 8) == 0x3FF)
                format = checked((int)RuntimeMetadataBuilder.Be32(xex, 28 + i * 8));
            if (format < 0 || RuntimeMetadataBuilder.Be32(xex, format + 4) != 1)
                throw new InvalidDataException("지원하지 않는 XEX 기본 압축 형식입니다.");
            int formatBytes = checked((int)RuntimeMetadataBuilder.Be32(xex, format));
            int virtualOffset = 0, fileOffset = header;
            List<Tuple<int, int, int>> blocks = new List<Tuple<int, int, int>>();
            for (int offset = format + 8; offset + 8 <= format + formatBytes; offset += 8)
            {
                int dataBytes = checked((int)RuntimeMetadataBuilder.Be32(xex, offset));
                int zeros = checked((int)RuntimeMetadataBuilder.Be32(xex, offset + 4));
                if (dataBytes > 0)
                {
                    RuntimeMetadataBuilder.CheckSpan(xex.Length, fileOffset, dataBytes);
                    blocks.Add(Tuple.Create(virtualOffset, checked(virtualOffset + dataBytes), fileOffset));
                }
                virtualOffset = checked(virtualOffset + dataBytes + zeros);
                fileOffset = checked(fileOffset + dataBytes);
            }
            // XexTool's flat image is laid out by RVA. Extend the last stored
            // block and the XEX page table for the new executable text section.
            int security = checked((int)RuntimeMetadataBuilder.Be32(xex, 16));
            int oldImageSize = checked((int)RuntimeMetadataBuilder.Be32(xex, security + 4));
            int oldPages = checked((int)RuntimeMetadataBuilder.Be32(xex, security + 0x180));
            int extraPages = (flat.Length - oldImageSize) / 0x10000;
            if (flat.Length < oldImageSize || (flat.Length - oldImageSize) % 0x10000 != 0 || oldPages != oldImageSize / 0x10000)
                throw new InvalidDataException("XEX 이미지 페이지 수가 다릅니다.");
            int securityEnd = checked(security + (int)RuntimeMetadataBuilder.Be32(xex, security));
            if (securityEnd != security + 0x184 + oldPages * 24) throw new InvalidDataException("XEX 페이지 테이블 구조가 다릅니다.");
            int shift = extraPages * 24, newHeader = (header + shift + 0xFFF) & ~0xFFF;
            int extension = flat.Length - virtualOffset;
            if (extension < 0 || RuntimeMetadataBuilder.Be32(xex, format + formatBytes - 4) != 0)
                throw new InvalidDataException("마지막 XEX 블록을 확장할 수 없습니다.");
            byte[] expanded = new byte[checked(newHeader + fileOffset - header + extension)];
            Buffer.BlockCopy(xex, 0, expanded, 0, securityEnd);
            Buffer.BlockCopy(xex, securityEnd, expanded, securityEnd + shift, header - securityEnd);
            Buffer.BlockCopy(xex, header, expanded, newHeader, fileOffset - header);
            int pe = BitConverter.ToInt32(flat, 0x3C);
            int sectionCount = BitConverter.ToUInt16(flat, pe + 6);
            int sectionTable = pe + 24 + BitConverter.ToUInt16(flat, pe + 20);
            int helperHeader = sectionTable + (sectionCount - 1) * 40;
            if (Encoding.ASCII.GetString(flat, helperHeader, 7) != ".kotext" ||
                BitConverter.ToUInt32(flat, helperHeader + 36) != 0x60000020)
                throw new InvalidDataException("보조 코드 섹션이 실행 가능한 코드로 선언되지 않았습니다.");
            int helperStart = BitConverter.ToInt32(flat, helperHeader + 12);
            int helperEnd = checked(helperStart + BitConverter.ToInt32(flat, helperHeader + 8));
            for (int i = 0; i < extraPages; i++)
            {
                int page = oldImageSize + i * 0x10000;
                // XEX section type 1 is CODE; type 3 is RODATA. Preserve the
                // alignment gap as RODATA and mark only helper pages as CODE.
                uint type = page < helperEnd && page + 0x10000 > helperStart ? 1U : 3U;
                RuntimeMetadataBuilder.PutBe32(expanded, securityEnd + i * 24, 0x10U | type);
            }
            RuntimeMetadataBuilder.PutBe32(expanded, 8, (uint)newHeader);
            RuntimeMetadataBuilder.PutBe32(expanded, security, (uint)(securityEnd - security + shift));
            RuntimeMetadataBuilder.PutBe32(expanded, security + 4, (uint)flat.Length);
            RuntimeMetadataBuilder.PutBe32(expanded, security + 0x180, (uint)(oldPages + extraPages));
            for (int i = 0; i < count; i++)
            {
                uint key = RuntimeMetadataBuilder.Be32(xex, 24 + i * 8);
                uint value = RuntimeMetadataBuilder.Be32(xex, 28 + i * 8);
                if ((key & 0xFF) != 0 && value >= securityEnd && value < header)
                    RuntimeMetadataBuilder.PutBe32(expanded, 28 + i * 8, value + (uint)shift);
            }
            int newFormat = format >= securityEnd ? format + shift : format;
            RuntimeMetadataBuilder.PutBe32(expanded, newFormat + formatBytes - 8,
                checked(RuntimeMetadataBuilder.Be32(xex, format + formatBytes - 8) + (uint)extension));
            Buffer.BlockCopy(flat, virtualOffset, expanded, newHeader + fileOffset - header, extension);
            for (int offset = 0; offset < originalFlat.Length; offset++)
            {
                if (flat[offset] == originalFlat[offset]) continue;
                int rva = offset;
                var block = blocks.FirstOrDefault(item => rva >= item.Item1 && rva < item.Item2);
                if (block == null) throw new InvalidDataException("생략된 XEX 영역에서 변경을 발견했습니다.");
                if (xex[block.Item3 + rva - block.Item1] != originalFlat[offset])
                    throw new InvalidDataException("실행 파일과 XEX의 원본 바이트가 다릅니다.");
                expanded[newHeader + block.Item3 - header + rva - block.Item1] = flat[offset];
            }
            string intermediate = Path.Combine(workRoot, "default_intermediate.xex");
            File.WriteAllBytes(intermediate, expanded);
            RunProcess(xexTool, "-c u -e u -o " + Quote(outputXex) + " " + Quote(intermediate), workRoot, Log);
            string roundtrip = Path.Combine(workRoot, "default_roundtrip.exe");
            RunProcess(xexTool, "-b " + Quote(roundtrip) + " " + Quote(outputXex), workRoot, Log);
            if (!flat.SequenceEqual(File.ReadAllBytes(roundtrip))) throw new InvalidDataException("XEX 재구성 결과가 번역 실행 파일과 다릅니다.");
            byte[] rebuiltXex = File.ReadAllBytes(outputXex);
            int rebuiltSecurity = checked((int)RuntimeMetadataBuilder.Be32(rebuiltXex, 16));
            for (int page = helperStart / 0x10000; page <= (helperEnd - 1) / 0x10000; page++)
                if ((RuntimeMetadataBuilder.Be32(rebuiltXex, rebuiltSecurity + 0x184 + page * 24) & 15) != 1)
                    throw new InvalidDataException("XEX 재구성 후 보조 코드 페이지가 실행 코드로 등록되지 않았습니다.");
        }

        private static void WriteOutput(string root, string relative, byte[] data)
        {
            string destination = RuntimeMetadataBuilder.SafePath(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            File.WriteAllBytes(destination, data);
        }

        private static void CopyGame(string sourceRoot, string destinationRoot, string patchedRoot)
        {
            Directory.CreateDirectory(destinationRoot);
            foreach (string file in Directory.GetFiles(sourceRoot))
            {
                string name = Path.GetFileName(file);
                string source = RuntimeMetadataBuilder.SafePath(sourceRoot, name);
                string replacement = RuntimeMetadataBuilder.SafePath(patchedRoot, name);
                File.Copy(File.Exists(replacement) ? replacement : source, Path.Combine(destinationRoot, name), false);
                File.SetAttributes(Path.Combine(destinationRoot, name), FileAttributes.Normal);
            }
            foreach (string directory in Directory.GetDirectories(sourceRoot))
            {
                string name = Path.GetFileName(directory);
                RuntimeMetadataBuilder.SafePath(sourceRoot, name);
                CopyGame(directory, Path.Combine(destinationRoot, name), Path.Combine(patchedRoot, name));
            }
        }

        internal static string RunProcess(string executable, string arguments, string workRoot, Action<string> logger)
        {
            if (!File.Exists(executable)) throw new FileNotFoundException("실행 도구가 없습니다.", executable);
            StringBuilder stdout = new StringBuilder(), stderr = new StringBuilder();
            ProcessStartInfo start = new ProcessStartInfo(executable, arguments);
            start.WorkingDirectory = workRoot;
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            using (Process process = new Process())
            {
                process.StartInfo = start;
                process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) { if (e.Data != null) stdout.AppendLine(e.Data); };
                process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e) { if (e.Data != null) stderr.AppendLine(e.Data); };
                process.Start(); process.BeginOutputReadLine(); process.BeginErrorReadLine(); process.WaitForExit();
                if (process.ExitCode != 0) throw new InvalidOperationException(Path.GetFileName(executable) + " 실행 실패 (" + process.ExitCode + "): " + stderr);
            }
            string result = stdout.ToString() + stderr.ToString();
            if (logger != null) logger(Path.GetFileName(executable) + " 실행 완료");
            return result;
        }

        internal static string Quote(string value)
        {
            return "\"" + System.Text.RegularExpressions.Regex.Replace(
                System.Text.RegularExpressions.Regex.Replace(value, "(\\\\*)\"", "$1$1\\\""), "(\\\\+)$", "$1$1") + "\"";
        }
        private void Log(string message) { if (log != null) log(message); }
        private void Progress(int value) { if (progress != null) progress(value); }
    }
}
