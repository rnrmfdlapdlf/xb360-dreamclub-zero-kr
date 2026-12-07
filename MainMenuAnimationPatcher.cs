using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace DreamClubZeroKoreanPatcher
{
    internal static class MainMenuAnimationPatcher
    {
        // The existing renderer and animator read glyph IDs and a count from
        // this initializer. Keep those routines and the native 50x60 UVs intact.
        private const int FunctionOffset = 0x24ACA0;
        private const int FunctionBytes = 0x1A8;
        private const int TableOffset = 0x80;
        private const int RecordBytes = 8;
        private const string OriginalHash = "375da7e07240a123ada53080dd71cfc7bd5c7a117b423ed520656fda1034520d";
        private static readonly byte[][] Glyphs = {
            new byte[] { 0, 1, 2 },          // 스토리
            new byte[] { 4, 5, 6 },          // 프로필
            new byte[] { 9, 10, 11, 12 },    // 포토앨범
            new byte[] { 16, 17 },           // 상점
            new byte[] { 20, 21, 22 },       // 노래방
            new byte[] { 29, 30, 31 },       // 꾸미기 (avoid the shared Japanese カ cell)
            new byte[] { 24, 25 },           // 옵션
            new byte[] { 38, 39, 40, 41 },   // 통신대전
            new byte[] { 34, 35, 36, 37 }    // 준비중… (the ellipsis has its own tile)
        };
        private static readonly int[] MenuLabels = { 0, 1, 2, 3, 4, 5, 6, 7, 7, 5, 5, 6, 6, 3, 3, 4, 4, 4, 4 };

        private static void Put(byte[] data, int offset, uint instruction)
        { RuntimeMetadataBuilder.PutBe32(data, offset, instruction); }

        internal static byte[] Apply(byte[] original, byte[] translated, string reportPath)
        {
            byte[] source = original.Skip(FunctionOffset).Take(FunctionBytes).ToArray();
            string hash;
            using (SHA256 sha = SHA256.Create())
                hash = BitConverter.ToString(sha.ComputeHash(source)).Replace("-", "").ToLowerInvariant();
            if (hash != OriginalHash || !source.SequenceEqual(translated.Skip(FunctionOffset).Take(FunctionBytes)))
                throw new InvalidDataException("메인 메뉴 애니메이션 코드가 원본과 일치하지 않습니다.");

            byte[] patch = new byte[FunctionBytes];
            for (int offset = 0; offset < patch.Length; offset += 4) Put(patch, offset, 0x60000000); // nop
            uint tableAddress = 0x82000000U + FunctionOffset + TableOffset;
            uint readyAddress = tableAddress + (uint)(MenuLabels.Length * RecordBytes);
            // Only volatile r8-r12 and CR6 are used, as in the original leaf function.
            uint[] code = {
                0x90830004,                 // stw r4,4(r3): retain the menu ID
                0x39600000,                 // li r11,0: invalid menu IDs have no tiles
                0x54AA063E,                 // clrlwi r10,r5,24: original enabled flag semantics
                0x2B0A0001,                 // cmplwi cr6,r10,1
                0x409A0020,                 // bne cr6,ready (+0x20)
                0x2B040012,                 // cmplwi cr6,r4,18
                0x41990044,                 // bgt cr6,done (+0x44)
                0x3D800000 | (tableAddress >> 16), // lis r12,table@h
                0x618C0000 | (tableAddress & 0xFFFF), // ori r12,r12,table@l
                0x548A1838,                 // slwi r10,r4,3: eight bytes per menu
                0x7D8C5214,                 // add r12,r12,r10
                0x4800000C,                 // b read
                0x3D800000 | (readyAddress >> 16),
                0x618C0000 | (readyAddress & 0xFFFF),
                0x896C0000,                 // read: lbz r11,0(r12): glyph count
                0x39400000,                 // li r10,0
                0x3923000C,                 // addi r9,r3,12: first glyph ID
                0x8D0C0001,                 // loop: lbzu r8,1(r12)
                0x91090000,                 // stw r8,0(r9)
                0x3929000C,                 // addi r9,r9,12: preserve animation-state fields
                0x394A0001,                 // addi r10,r10,1
                0x7F0A5840,                 // cmplw cr6,r10,r11
                0x4198FFEC,                 // blt cr6,loop
                0x916300BC,                 // done: stw r11,188(r3): box count
                0x4E800020                  // blr
            };
            if (code.Length * 4 > TableOffset || TableOffset + (MenuLabels.Length + 1) * RecordBytes > FunctionBytes)
                throw new InvalidDataException("메인 메뉴 애니메이션 패치가 원래 함수 영역을 초과했습니다.");
            for (int i = 0; i < code.Length; i++) Put(patch, i * 4, code[i]);
            for (int menu = 0; menu <= MenuLabels.Length; menu++)
            {
                byte[] glyphs = Glyphs[menu == MenuLabels.Length ? 8 : MenuLabels[menu]];
                int offset = TableOffset + menu * RecordBytes;
                Array.Clear(patch, offset, RecordBytes);
                patch[offset] = (byte)glyphs.Length;
                Buffer.BlockCopy(glyphs, 0, patch, offset + 1, glyphs.Length);
            }
            Buffer.BlockCopy(patch, 0, translated, FunctionOffset, patch.Length);
            var report = new {
                functionOffset = FunctionOffset, functionBytes = FunctionBytes, originalSha256 = hash,
                menuLabelIndices = MenuLabels, labelGlyphIds = Glyphs,
                nativeGlyphUvSize = new[] { 50, 60 }, originalAnimationAndDrawCodePreserved = true,
                gameRuntimeVerified = false
            };
            File.WriteAllText(reportPath, new JavaScriptSerializer().Serialize(report));
            return translated;
        }
    }
}
