using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DreamClubZeroKoreanPatcher
{
    internal static class KaraokeCheatPatcher
    {
        private const int RequestStart = 0x148468;
        private const int RequestEnd = 0x14867C;
        private const int Refusal = 0x148638;
        private const int Approval = 0x14851C;
        private const string RequestSignature =
            "5899B695A2E34FA2ACF895B95766C9857F6223AB4B61F951A365B0A967F4A713";
        private const int SeatStart = 0x143840;
        private const int SeatEnd = 0x1438C0;
        private const int SongTableReset = 0x143858;
        private const uint SongTableResetWord = 0x419A0060;
        private const uint Nop = 0x60000000;
        private const string SeatSignature =
            "5328D7542F7CBA3A16FEF5CE8381FEF64958A1486E5057D53E82FED1158C168D";
        private const int ScoreStart = 0x1FCDB8;
        private const int ScoreEnd = 0x1FCF00;
        private const string ScoreSignature =
            "E5A48696D7530592A3AAA67E6CB5CE64137A1DDD2AE09DAA4EE4654F79EC7FF2";
        private const int ScoreTable = 0x83ED38;
        private const int ScoreTableEnd = 0x83ED74;
        private const int Penalty = 0x83ED6C;
        private const string TableSignature =
            "3B2BEF5DE6906B9DE546D51396D1F8182C6F6A7957E1B4FBEE17195AECFB4CED";

        public static void Apply(byte[] original, byte[] translated, bool alwaysApprove,
            bool noScoreLoss, string reportPath)
        {
            // Validate every requested option before changing either one.
            if (alwaysApprove)
            {
                VerifyUnchanged(original, translated, RequestStart, RequestEnd, RequestSignature);
                VerifyUnchanged(original, translated, SeatStart, SeatEnd, SeatSignature);
                if (Get32(translated, SongTableReset) != SongTableResetWord)
                    throw new InvalidDataException("제로 가라오케 곡 수락 분기의 명령이 다릅니다.");
            }
            if (noScoreLoss)
            {
                VerifyUnchanged(original, translated, ScoreStart, ScoreEnd, ScoreSignature);
                VerifyUnchanged(original, translated, ScoreTable, ScoreTableEnd, TableSignature);
            }

            uint approvalBranch = 0x48000000U | (unchecked((uint)(Approval - Refusal)) & 0x03FFFFFCU);
            // Zero uses request 0x11 and next state 0x3E. Enter the complete approval
            // path, which initializes the context and handles special song events.
            // Keep the request checks, their side effects and all other requests.
            if (alwaysApprove) Put32(translated, Refusal, approvalBranch);

            // When a host sits down, her song acceptance tables are filled with 1
            // only if the affinity roll passed. Otherwise every song shows a refusal.
            // Skip that one branch so the tables are always filled. Song price checks
            // and the host number range check stay intact.
            if (alwaysApprove) Put32(translated, SongTableReset, Nop);

            // Zero multiplies a combo factor by a separate four-entry judgment table:
            // [0, +1, -1, +2]. Both wrong input and missed notes use judgment 2.
            // Change only that dedicated -1; leave combo factors, awards and clamps.
            if (noScoreLoss) Put32(translated, Penalty, 0);

            File.WriteAllText(reportPath, RuntimeMetadataBuilder.Json.Serialize(new
            {
                alwaysApprove = alwaysApprove,
                noScoreLoss = noScoreLoss,
                approvalOffset = Approval,
                refusalOffset = Refusal,
                approvalBranch = approvalBranch.ToString("X8"),
                songTableResetOffset = SongTableReset,
                penaltyOffset = Penalty,
                modifiedWordCount = (alwaysApprove ? 2 : 0) + (noScoreLoss ? 1 : 0),
                gameRuntimeTested = false
            }), new UTF8Encoding(false));
        }

        private static void VerifyUnchanged(byte[] original, byte[] translated,
            int start, int end, string signature)
        {
            if (original.Length < end || translated.Length < end)
                throw new InvalidDataException("제로 가라오케 치트의 원본 범위를 확인할 수 없습니다.");
            using (SHA256 hash = SHA256.Create())
                if (BitConverter.ToString(hash.ComputeHash(original, start, end - start)).Replace("-", "") != signature)
                    throw new InvalidDataException("제로 가라오케 치트와 호환되는 게임 바이너리가 아닙니다.");
            for (int i = start; i < end; i++)
                if (original[i] != translated[i])
                    throw new InvalidDataException("제로 가라오케 코드 또는 점수표가 이미 변경되어 있습니다.");
        }

        private static uint Get32(byte[] data, int offset)
        {
            return (uint)data[offset] << 24 | (uint)data[offset + 1] << 16 |
                (uint)data[offset + 2] << 8 | data[offset + 3];
        }

        private static void Put32(byte[] data, int offset, uint value)
        {
            data[offset] = (byte)(value >> 24);
            data[offset + 1] = (byte)(value >> 16);
            data[offset + 2] = (byte)(value >> 8);
            data[offset + 3] = (byte)value;
        }
    }
}
