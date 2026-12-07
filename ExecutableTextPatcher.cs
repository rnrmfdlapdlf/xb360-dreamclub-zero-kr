using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DreamClubZeroKoreanPatcher
{
    // Offsets address XexTool's loaded image of the verified Zero executable.
    internal static class ExecutableTextPatcher
    {
        private const uint Base = 0x82000000;
        private static uint Word(byte[] data, int offset) { return RuntimeMetadataBuilder.Be32(data, offset); }
        private static void Put(byte[] data, int offset, uint value) { RuntimeMetadataBuilder.PutBe32(data, offset, value); }
        private static int Align(int value, int alignment) { return checked((value + alignment - 1) & ~(alignment - 1)); }
        private static void Le(byte[] data, int offset, uint value) { Buffer.BlockCopy(BitConverter.GetBytes(value), 0, data, offset, 4); }
        private static uint Branch(int from, int to, bool link)
        {
            int delta = checked(to - from);
            if ((delta & 3) != 0 || delta < -0x2000000 || delta >= 0x2000000) throw new InvalidDataException("보조 코드 분기 거리가 너무 깁니다.");
            return 0x48000000U | ((uint)delta & 0x03FFFFFCU) | (link ? 1U : 0U);
        }

        private sealed class Code
        {
            internal readonly int Start;
            internal readonly List<uint> Words = new List<uint>();
            private readonly Dictionary<string, int> labels = new Dictionary<string, int>();
            private readonly List<Tuple<int, string, uint>> jumps = new List<Tuple<int, string, uint>>();
            internal Code(int start) { Start = start; }
            internal int Position { get { return Start + Words.Count * 4; } }
            internal void Emit(uint word) { Words.Add(word); }
            internal void Label(string name) { labels.Add(name, Position); }
            internal void B(int target, bool link = false) { Emit(Branch(Position, target, link)); }
            internal void B(string name, uint condition = 0x48000000)
            { jumps.Add(Tuple.Create(Words.Count, name, condition)); Emit(0); }
            internal void Li(int reg, int value) { Emit(0x38000000U | ((uint)reg << 21) | (ushort)value); }
            internal void Addi(int reg, int source, int value) { Emit(0x38000000U | ((uint)reg << 21) | ((uint)source << 16) | (ushort)value); }
            internal void Address(int reg, uint address)
            { Emit(0x3C000000U | ((uint)reg << 21) | (ushort)((address + 0x8000U) >> 16)); Addi(reg, reg, (short)address); }
            internal void Mr(int reg, int source) { Emit(0x7C000378U | ((uint)source << 21) | ((uint)reg << 16) | ((uint)source << 11)); }
            internal void Cmp(int reg, int value) { Emit(0x2F000000U | ((uint)reg << 16) | (ushort)value); }
            internal void Lbz(int reg, int source, int offset) { Emit(0x88000000U | ((uint)reg << 21) | ((uint)source << 16) | (ushort)offset); }
            internal byte[] Finish()
            {
                foreach (var jump in jumps)
                {
                    int delta = labels[jump.Item2] - (Start + jump.Item1 * 4);
                    if (jump.Item3 != 0x48000000 && (delta < -32768 || delta > 32764)) throw new InvalidDataException("조건 분기 거리 오류");
                    Words[jump.Item1] = jump.Item3 | ((uint)delta & (jump.Item3 == 0x48000000 ? 0x03FFFFFCU : 0xFFFCU));
                }
                byte[] bytes = new byte[Words.Count * 4];
                for (int i = 0; i < Words.Count; i++) Put(bytes, i * 4, Words[i]);
                return bytes;
            }
        }

        private sealed class Relocation
        {
            public string id { get; set; }
            public int originalOffset { get; set; }
            public int offset { get; set; }
            public int bytes { get; set; }
            public string encoding { get; set; }
            public List<int> pointers { get; set; }
            public List<int> instructions { get; set; }
            public string kind { get; set; }
        }

        internal static byte[] Apply(byte[] original, byte[] translated, TextGroup group, RuntimeMetadataBuilder metadata, string report)
        {
            if (!original.Skip(0x105414).Take(0x64).SequenceEqual(translated.Skip(0x105414).Take(0x64)))
                throw new InvalidDataException("이름 치환 상수는 원문을 보존해야 합니다.");
            int pe = BitConverter.ToInt32(original, 0x3C), optional = pe + 24;
            int count = BitConverter.ToUInt16(original, pe + 6), table = optional + BitConverter.ToUInt16(original, pe + 20);
            int virtualEnd = original.Length;
            for (int i = 0; i < count; i++)
                virtualEnd = Math.Max(virtualEnd, checked(BitConverter.ToInt32(original, table + i * 40 + 12) +
                    Math.Max(BitConverter.ToInt32(original, table + i * 40 + 8), BitConverter.ToInt32(original, table + i * 40 + 16))));
            int start = Align(virtualEnd, 0x10000), header = table + count * 40;
            if (header + 40 > BitConverter.ToInt32(original, optional + 60) || original.Skip(header).Take(40).Any(b => b != 0))
                throw new InvalidDataException("한국어 보조 섹션 헤더 공간이 없습니다.");
            List<Relocation> items = new List<Relocation>();
            HashSet<int> nativeDlcSources = DlcReferencePatcher.SourceOffsets(original);
            using (MemoryStream payload = new MemoryStream())
            {
                Action<byte[]> append = chunk => payload.Write(chunk, 0, chunk.Length);
                Action pad = () => { while ((payload.Position & 3) != 0) payload.WriteByte(0); };
                foreach (TextEntry entry in group.entries.Where(entry => entry.relocated))
                {
                    TextField field = entry.fields.Single();
                    pad();
                    byte[] text = metadata.Encode(metadata.Translations[entry.id], field.encoding);
                    items.Add(new Relocation { id = entry.id, originalOffset = field.offset, offset = start + (int)payload.Position,
                        bytes = text.Length, encoding = field.encoding, kind = entry.kind, pointers = new List<int>(), instructions = new List<int>() });
                    append(text); payload.WriteByte(0); if (field.encoding == "utf-16-be") payload.WriteByte(0);
                }
                pad();
                int aliasTable = start + (int)payload.Position;
                foreach (Relocation item in items.Where(item => item.encoding == "cp932").OrderBy(item => item.originalOffset))
                {
                    byte[] pair = new byte[8]; Put(pair, 0, Base + (uint)item.originalOffset); Put(pair, 4, Base + (uint)item.offset); append(pair);
                }
                append(new byte[8]);
                int bareToken = start + (int)payload.Position;
                append(RuntimeMetadataBuilder.ShiftJis.GetBytes("○○○○○○\0")); pad();
                var targets = items.Where(item => item.kind == "system_text_candidate").ToDictionary(item => Base + (uint)item.originalOffset);
                // Patch aligned data pointers. A shared lis instruction stays intact;
                // address instructions instead branch through a three-word bridge.
                for (int offset = 0x400; offset < original.Length - 3; offset += 4)
                {
                    uint word = Word(original, offset); Relocation item;
                    if (offset < 0x130000 || offset >= 0x7BEE00)
                    {
                        if (DlcReferencePatcher.IsReferencePointer(offset)) continue;
                        if (targets.TryGetValue(word, out item)) { Put(translated, offset, Base + (uint)item.offset); item.pointers.Add(offset); }
                        continue;
                    }
                    if ((word >> 26) != 15 || ((word >> 16) & 31) != 0) continue;
                    int reg = (int)((word >> 21) & 31);
                    for (int low = offset + 4; low <= offset + 64 && low < 0x7BEE00; low += 4)
                    {
                        uint instruction = Word(original, low); int opcode = (int)(instruction >> 26);
                        int source = opcode == 24 ? (int)((instruction >> 21) & 31) : (int)((instruction >> 16) & 31);
                        if ((opcode == 14 || opcode == 24) && source == reg)
                        {
                            uint address = unchecked(((word & 65535) << 16) + (opcode == 14 ? (uint)(int)(short)instruction : instruction & 65535));
                            if (targets.TryGetValue(address, out item))
                            {
                                if (item.instructions.Contains(low)) continue;
                                int destination = opcode == 24 ? (int)((instruction >> 16) & 31) : (int)((instruction >> 21) & 31);
                                Code bridge = new Code(start + (int)payload.Position);
                                bridge.Address(destination, Base + (uint)item.offset); bridge.B(low + 4);
                                Put(translated, low, Branch(low, bridge.Start, false)); append(bridge.Finish()); item.instructions.Add(low);
                            }
                        }
                        // Stop after the lis register is overwritten or after a call.
                        if (opcode == 18 && (instruction & 1) != 0) break;
                        if ((opcode == 14 || opcode == 15 || opcode == 32 || opcode == 34) && ((instruction >> 21) & 31) == reg) break;
                        if (opcode == 24 && ((instruction >> 16) & 31) == reg) break;
                    }
                }
                foreach (Relocation item in items.Where(item => item.kind == "system_text_candidate"))
                    if (item.pointers.Count == 0 && item.instructions.Count == 0 && !nativeDlcSources.Contains(item.originalOffset))
                        throw new InvalidDataException("시스템 번역 참조를 찾지 못했습니다: " + item.id);
                var dlcReferences = DlcReferencePatcher.Preserve(original, translated, payload, start);
                pad();
                Action<int, int> aliasHook = (entry, reg) =>
                {
                    if (Word(original, entry) != 0x7D8802A6) throw new InvalidDataException("표시 함수 원본이 다릅니다.");
                    Code code = new Code(start + (int)payload.Position);
                    code.Address(11, Base + (uint)aliasTable);
                    code.Label("next"); code.Emit(0x814B0000); code.Cmp(10, 0); code.B("done", 0x419A0000);
                    code.Emit(0x7F000040U | ((uint)reg << 16) | (10U << 11)); // cmplw cr6,reg,r10
                    code.B("found", 0x419A0000); code.Addi(11, 11, 8); code.B("next");
                    code.Label("found"); code.Emit(0x800B0004U | ((uint)reg << 21));
                    code.Label("done"); code.Emit(0x7D8802A6); code.B(entry + 4);
                    Put(translated, entry, Branch(entry, code.Start, false)); append(code.Finish());
                };
                aliasHook(0x367AB8, 3); // Native CP932 draw entry.
                aliasHook(0x251120, 5); // Native message buffer preparation.

                // Preserve native full-name and Japanese honorific tokens, and
                // substitute exactly six circles followed by Korean text.
                Code dialogue = new Code(start + (int)payload.Position);
                dialogue.B(0x38CB40, true); dialogue.Cmp(3, 0); dialogue.B("fallback", 0x409A0000); dialogue.B(0x25138C);
                dialogue.Label("fallback"); dialogue.Mr(4, 18); dialogue.Li(5, 12); dialogue.Mr(3, 30); dialogue.B(0x38CB40, true);
                dialogue.Cmp(3, 0); dialogue.B("other", 0x409A0000);
                ExactSix(dialogue, 30, 29, "other");
                dialogue.Mr(6, 24); dialogue.Addi(5, 1, 0x50); dialogue.Cmp(15, 1); dialogue.B("given", 0x419A0000);
                dialogue.B("copy", 0x41980000); dialogue.Mr(6, 23); dialogue.Addi(5, 1, 0x6A); dialogue.B("copy");
                dialogue.Label("given"); dialogue.Mr(6, 25); dialogue.Addi(5, 1, 0x5D);
                dialogue.Label("copy"); dialogue.Mr(27, 6); dialogue.Emit(0x209F002D); dialogue.Emit(0x7C7FE214); dialogue.B(0x38C358, true);
                dialogue.Emit(0x7FFFDA14); dialogue.Addi(29, 29, 12); dialogue.Addi(30, 30, 12); dialogue.B(0x25153C);
                dialogue.Label("other"); dialogue.B(0x251484);
                Check(original, 0x251380, 0x4813B7C1); Put(translated, 0x251380, Branch(0x251380, dialogue.Start, true)); append(dialogue.Finish());

                Code formatter = new Code(start + (int)payload.Position);
                formatter.Mr(11, 3); formatter.Li(30, 0); formatter.Label("length"); formatter.Emit(0x7D5E58AE); formatter.Cmp(10, 0);
                formatter.B("append", 0x419A0000); formatter.Addi(30, 30, 1); formatter.B("length");
                formatter.Label("append"); formatter.B(0x38C270, true); formatter.Emit(0x9BDF0018); formatter.B(0x228CA8);
                Check(original, 0x228CA4, 0x481635CD); Put(translated, 0x228CA4, Branch(0x228CA4, formatter.Start, true)); append(formatter.Finish());

                Code initialize = new Code(start + (int)payload.Position);
                initialize.Emit(0x557B003E); initialize.Emit(0x93610050); initialize.B(0x228B50);
                Check(original, 0x228B0C, 0x557B003E); Put(translated, 0x228B0C, Branch(0x228B0C, initialize.Start, false)); append(initialize.Finish());

                Code mail = new Code(start + (int)payload.Position);
                mail.Address(4, 0x82105444); mail.B(0x38D3C8, true); mail.Cmp(3, 0); mail.B("bare", 0x419A0000);
                mail.Li(28, 16); mail.Emit(0x83610050); mail.B(0x228B5C);
                mail.Label("bare"); mail.Mr(3, 31); mail.Label("search"); mail.Address(4, Base + (uint)bareToken); mail.B(0x38D3C8, true);
                mail.Cmp(3, 0); mail.B("return", 0x419A0000); mail.Mr(29, 3);
                // Reject a six-circle suffix inside a longer circle token.
                mail.Lbz(10, 29, 12); mail.Cmp(10, 0x81); mail.B("previous", 0x409A0000);
                mail.Lbz(10, 29, 13); mail.Cmp(10, 0x9B); mail.B("skip", 0x419A0000);
                mail.Label("previous"); mail.Emit(0x7D7FE850); mail.Cmp(11, 2); mail.B("found", 0x41980000);
                mail.Lbz(10, 29, -2); mail.Cmp(10, 0x81); mail.B("found", 0x409A0000);
                mail.Lbz(10, 29, -1); mail.Cmp(10, 0x9B); mail.B("skip", 0x419A0000);
                mail.Label("found"); mail.Mr(3, 29); mail.Li(28, 12); mail.Lbz(27, 26, 24); mail.B("return");
                mail.Label("skip"); mail.Addi(3, 29, 2); mail.B("search");
                mail.Label("return"); mail.B(0x228B5C);
                Check(original, 0x228B58, 0x48164871); Put(translated, 0x228B58, Branch(0x228B58, mail.Start, true)); append(mail.Finish());
                Check(original, 0x228B4C, 0x3BEB0010); Put(translated, 0x228B4C, 0x7FEBE214); // add r31,r11,r28

                byte[] bytes = payload.ToArray();
                byte[] result = new byte[Align(start + bytes.Length, 0x10000)];
                Buffer.BlockCopy(translated, 0, result, 0, translated.Length); Buffer.BlockCopy(bytes, 0, result, start, bytes.Length);
                byte[] name = Encoding.ASCII.GetBytes(".kotext"); Buffer.BlockCopy(name, 0, result, header, name.Length);
                Le(result, header + 8, (uint)bytes.Length); Le(result, header + 12, (uint)start);
                Le(result, header + 16, (uint)Align(bytes.Length, 512)); Le(result, header + 20, (uint)start); Le(result, header + 36, 0x60000020);
                Buffer.BlockCopy(BitConverter.GetBytes((ushort)(count + 1)), 0, result, pe + 6, 2);
                Le(result, optional + 4, checked(BitConverter.ToUInt32(original, optional + 4) + (uint)Align(bytes.Length, 512)));
                Le(result, optional + 56, (uint)result.Length); Le(result, optional + 64, 0);
                File.WriteAllText(report, RuntimeMetadataBuilder.Json.Serialize(new { format = "zero-executable-text-v1", sectionOffset = start,
                    sectionBytes = bytes.Length, aliases = items, aliasTable, nameTokenPatched = true, dlcReferences,
                    codeHooks = new[] { 0x367AB8, 0x251120, 0x251380, 0x228CA4, 0x228B0C, 0x228B58, 0x228B4C } }), new UTF8Encoding(false));
                return result;
            }
        }

        private static void ExactSix(Code code, int pointer, int consumed, string reject)
        {
            code.Lbz(10, pointer, 12); code.Cmp(10, 0x81); code.B("previous", 0x409A0000);
            code.Lbz(10, pointer, 13); code.Cmp(10, 0x9B); code.B(reject, 0x419A0000);
            code.Label("previous"); code.Cmp(consumed, 2); code.B("exact", 0x41980000);
            code.Lbz(10, pointer, -2); code.Cmp(10, 0x81); code.B("exact", 0x409A0000);
            code.Lbz(10, pointer, -1); code.Cmp(10, 0x9B); code.B(reject, 0x419A0000); code.Label("exact");
        }

        private static void Check(byte[] original, int offset, uint expected)
        { if (Word(original, offset) != expected) throw new InvalidDataException("제로 이름 코드 원본이 다릅니다: " + offset.ToString("X")); }
    }
}
