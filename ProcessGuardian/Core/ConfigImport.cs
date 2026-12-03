using System.Text.Json;

namespace ProcessGuardian
{
    public class SlotData
    {
        public string Path { get; set; } = "";
        public string Args { get; set; } = "";
    }

    /// <summary>가져오기 파일에서 읽은 값. 파일에 없는 항목은 null(현재 값 유지).</summary>
    public sealed record ImportedConfig(
        IReadOnlyList<SlotData>? Slots,
        int? MonitoringIntervalSec,
        int? MemoryThresholdMB,
        string? WebhookUrl,
        bool? UseWindowsEventLog,
        bool? UseHangDetection);

    /// <summary>
    /// 설정 내보내기 JSON을 검증하며 읽는다. 기존 상태를 건드리기 전에 파일 전체를 검사하므로,
    /// 중간 항목이 잘못된 파일을 가져와도 기존 슬롯이 지워진 채 남지 않는다.
    /// </summary>
    public static class ConfigImport
    {
        public static ImportedConfig Parse(string json)
        {
            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(json);
            }
            catch (JsonException ex)
            {
                throw new FormatException($"Invalid JSON: {ex.Message}", ex);
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    throw new FormatException("The settings file must contain a JSON object.");

                List<SlotData>? slots = null;
                if (root.TryGetProperty("slots", out var slotsElem))
                {
                    if (slotsElem.ValueKind != JsonValueKind.Array)
                        throw new FormatException("'slots' must be an array.");

                    slots = new List<SlotData>();
                    int index = 0;
                    foreach (var slotElem in slotsElem.EnumerateArray())
                    {
                        if (slotElem.ValueKind != JsonValueKind.Object
                            || !slotElem.TryGetProperty("path", out var pathElem)
                            || pathElem.ValueKind != JsonValueKind.String)
                            throw new FormatException($"slots[{index}].path is missing or not a string.");

                        string args = "";
                        if (slotElem.TryGetProperty("args", out var argsElem) && argsElem.ValueKind != JsonValueKind.Null)
                        {
                            if (argsElem.ValueKind != JsonValueKind.String)
                                throw new FormatException($"slots[{index}].args must be a string.");
                            args = argsElem.GetString() ?? "";
                        }

                        slots.Add(new SlotData { Path = pathElem.GetString() ?? "", Args = args });
                        index++;
                    }
                }

                int? interval = ReadInt(root, "monitoringInterval");
                int? memory = ReadInt(root, "memoryThresholdMB");

                return new ImportedConfig(
                    slots,
                    interval.HasValue ? SettingsLimits.ClampIntervalSec(interval.Value) : null,
                    memory.HasValue ? SettingsLimits.ClampMemoryMB(memory.Value) : null,
                    ReadString(root, "webhookUrl"),
                    ReadBool(root, "useWindowsEventLog"),
                    ReadBool(root, "useHangDetection"));
            }
        }

        private static int? ReadInt(JsonElement root, string name)
        {
            if (!root.TryGetProperty(name, out var value)) return null;
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int number))
                throw new FormatException($"'{name}' must be an integer.");
            return number;
        }

        private static bool? ReadBool(JsonElement root, string name)
        {
            if (!root.TryGetProperty(name, out var value)) return null;
            return value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => throw new FormatException($"'{name}' must be true or false."),
            };
        }

        private static string? ReadString(JsonElement root, string name)
        {
            if (!root.TryGetProperty(name, out var value)) return null;
            return value.ValueKind switch
            {
                JsonValueKind.String => value.GetString() ?? "",
                JsonValueKind.Null => "",
                _ => throw new FormatException($"'{name}' must be a string."),
            };
        }
    }
}
