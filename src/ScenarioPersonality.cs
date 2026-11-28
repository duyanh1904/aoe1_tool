using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AoeUnitTool
{
    static class ScenarioPersonality
    {
        // Recognize the classic layout: 16 length-prefixed personality names,
        // 16 script records, then the -99 section separator. Restrict editing
        // to records containing only personality text (third length).
        static int FindRecord(ScenarioFile scenario, int player)
        {
            byte[] body = scenario.Body;
            int limit = scenario.TileOff - 8;
            int found = -1;
            for (int start = 0; start < limit - 196; start++)
            {
                int p = start;
                int i;
                for (i = 0; i < 16 && p + 2 <= limit; i++)
                {
                    int len = Bin.U16(body, p);
                    p += 2;
                    if (len < 1 || len > 255 || len > limit - p) break;
                    int end = p + len;
                    while (p < end && body[p] >= 32) p++;
                    if (p != end) break;
                }
                if (i != 16) continue;
                int record = -1;
                for (i = 0; i < 16 && p + 12 <= limit; i++)
                {
                    if (Bin.U32(body, p) != 0 || Bin.U32(body, p + 4) != 0) break;
                    uint len = Bin.U32(body, p + 8);
                    if (len > limit - p - 12) break;
                    if (i == player && len > 0) record = p + 8;
                    p += 12 + (int)len;
                }
                if (i != 16 || record < 0 || p + 4 > limit || Bin.U32(body, p) != unchecked((uint)-99)) continue;
                if (found >= 0 && found != record) throw new InvalidDataException("Không xác định được khối AI của phe này.");
                found = record;
            }
            if (found < 0) throw new InvalidDataException("Phe này không có cấu hình AI nhúng ở định dạng được hỗ trợ.");
            return found;
        }

        public static void SaveCopy(string source, string destination, int player, int level)
        {
            if (player < 0 || player >= 8 || level < 1 || level >= AiPersonality.Levels.Length)
                throw new ArgumentOutOfRangeException();
            var scenario = ScenarioFile.Load(source);
            int record = FindRecord(scenario, player);
            int length = (int)Bin.U32(scenario.Body, record);
            // Single-byte encoding preserves original comments in legacy code pages.
            var encoding = Encoding.GetEncoding(28591);
            string script = encoding.GetString(scenario.Body, record + 4, length);
            var lines = new List<string>();
            using (var reader = new StringReader(script))
            {
                string line;
                while ((line = reader.ReadLine()) != null) lines.Add(line);
            }
            if (script.IndexOf('\0') >= 0 || !lines.Any(l => l.Trim().Equals("END", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Không nhận diện được nội dung file tính cách.");
            AiPersonality.SetLevel(lines, level);
            byte[] replacement = encoding.GetBytes(string.Join("\r\n", lines) + "\r\n");
            byte[] body = new byte[scenario.Body.Length - length + replacement.Length];
            Buffer.BlockCopy(scenario.Body, 0, body, 0, record);
            Bin.W32(body, record, (uint)replacement.Length);
            Buffer.BlockCopy(replacement, 0, body, record + 4, replacement.Length);
            int tail = record + 4 + length;
            Buffer.BlockCopy(scenario.Body, tail, body, record + 4 + replacement.Length, scenario.Body.Length - tail);
            string temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination)), Path.GetRandomFileName());
            try
            {
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                {
                    output.Write(scenario.Raw, 0, scenario.BodyOff);
                    byte[] compressed = Bin.Deflate(body);
                    output.Write(compressed, 0, compressed.Length);
                }
                ScenarioFile.Load(temp);
                File.Move(temp, destination); // A copy always needs a new filename.
            }
            finally { File.Delete(temp); }
        }
    }
}
