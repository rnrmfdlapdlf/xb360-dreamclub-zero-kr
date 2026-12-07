using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DreamClubZeroKoreanPatcher
{
    // Zero compares predecessor DLC package names to these keys byte for byte.
    // Keep a separate Japanese copy so display translations can remain Korean.
    internal static class DlcReferencePatcher
    {
        private const uint Base = 0x82000000;
        private const int Table = 0xA512C0;
        private const int Count = 132;

        internal sealed class Reference
        {
            public int index { get; set; }
            public int pointerOffset { get; set; }
            public int originalOffset { get; set; }
            public int offset { get; set; }
            public int bytes { get; set; }
            public string sourceSha256 { get; set; }
        }

        private static void VerifyOriginal(byte[] original)
        {
            if (original.Length < Table + Count * 16 ||
                DlcPatcher.Hash(original.Skip(Table).Take(Count * 16).ToArray()) !=
                    "f2c1c560a1ac0859a2b807844a79fc3bfb9fb066f75fe20601f224b800add4ea" ||
                DlcPatcher.Hash(original.Skip(0x18BED0).Take(0x224).ToArray()) !=
                    "a46ed552ce111110cf7807073885202be3dfea4e862288535466f1d7b72e197d")
                throw new InvalidDataException("전작 DLC 대조표 원본이 다릅니다.");
        }

        internal static bool IsReferencePointer(int offset)
        { return offset >= Table && offset < Table + Count * 16 && (offset - Table) % 16 == 0; }

        internal static HashSet<int> SourceOffsets(byte[] original)
        {
            VerifyOriginal(original);
            var offsets = new HashSet<int>();
            for (int i = 0; i < Count; i++)
                offsets.Add(checked((int)(RuntimeMetadataBuilder.Be32(original, Table + i * 16) - Base)));
            return offsets;
        }

        internal static List<Reference> Preserve(byte[] original, byte[] translated, Stream payload, int section)
        {
            VerifyOriginal(original);
            if (!original.Skip(0x18BED0).Take(0x224).SequenceEqual(translated.Skip(0x18BED0).Take(0x224)))
                throw new InvalidDataException("전작 DLC 대조 코드가 변경되었습니다.");
            var references = new List<Reference>();
            for (int i = 0; i < Count; i++)
            {
                int pointer = Table + i * 16;
                if (!original.Skip(pointer + 4).Take(12).SequenceEqual(translated.Skip(pointer + 4).Take(12)))
                    throw new InvalidDataException("전작 DLC 아이템 식별자가 변경되었습니다.");
                int source = checked((int)(RuntimeMetadataBuilder.Be32(original, pointer) - Base));
                if (source < 0x400 || source >= 0x130000)
                    throw new InvalidDataException("전작 DLC 이름 주소가 올바르지 않습니다.");
                int end = source;
                while (end < original.Length && end - source < 256 && original[end] != 0) end++;
                if (end == source || end == original.Length || original[end] != 0)
                    throw new InvalidDataException("전작 DLC 이름의 종료 문자가 없습니다.");
                while ((payload.Position & 3) != 0) payload.WriteByte(0);
                int target = checked(section + (int)payload.Position);
                payload.Write(original, source, end - source + 1);
                RuntimeMetadataBuilder.PutBe32(translated, pointer, Base + (uint)target);
                references.Add(new Reference { index = i, pointerOffset = pointer, originalOffset = source,
                    offset = target, bytes = end - source, sourceSha256 = DlcPatcher.Hash(original.Skip(source).Take(end - source).ToArray()) });
            }
            return references;
        }
    }
}
