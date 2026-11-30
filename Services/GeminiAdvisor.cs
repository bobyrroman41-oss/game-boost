using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace GameBoost.Services;

public static class GeminiAdvisor
{
    private static readonly string[] Models = ["gemini-2.5-flash", "gemini-2.0-flash", "gemini-flash-latest"];

    public static async Task<string> DiagnoseAsync(string? apiKey, string facts, CancellationToken cancellationToken = default)
    {
        var local = LocalVerdict(facts);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return "Ключ Gemini не задан, поэтому вывод местный.\n" + local
                   + "\nБесплатный ключ создаётся в Google AI Studio и вставляется в настройки.";
        }

        try
        {
            var remote = await AskGemini(apiKey.Trim(), facts, cancellationToken);
            return remote + "\n\nМестная сверка: " + local;
        }
        catch (Exception ex)
        {
            return "Gemini не ответила: " + ex.Message + "\n" + local;
        }
    }

    public static string LocalVerdict(string facts)
    {
        var noCpuTemp = facts.Contains("нет датчика", StringComparison.OrdinalIgnoreCase);
        var tempNote = noCpuTemp
            ? "Температуры процессора в замерах нет, поэтому разгонять его вслепую не стоит. "
            : "Если температура уже около 80° и выше, разгон только сократит запас. ";
        return tempNote
               + "Когда процессор и видеокарта упираются одновременно, прибавка обычно несколько кадров, не десятки. "
               + "Напряжение не поднимай. Частоту памяти меняют только в BIOS.";
    }

    private static async Task<string> AskGemini(string apiKey, string facts, CancellationToken cancellationToken)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
        var prompt = "Ты инженер по игровым ПК. Ответь по-русски, коротко, 5-7 предложений. "
                     + "По замерам скажи, целесообразен ли разгон процессора, видеокарты и оперативной памяти. "
                     + "Не предлагай отключать античит, поднимать напряжение или менять тайминги памяти из Windows. "
                     + "Если данных о температуре нет, так и скажи. Замеры:\n" + facts;
        var payload = JsonSerializer.Serialize(new
        {
            contents = new[]
            {
                new { parts = new[] { new { text = prompt } } }
            }
        });

        string? lastError = null;
        foreach (var model in Models)
        {
            var url = $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent?key={Uri.EscapeDataString(apiKey)}";
            using var response = await http.PostAsync(url, new StringContent(payload, Encoding.UTF8, "application/json"), cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                lastError = Trim(body);
                continue;
            }

            using var json = JsonDocument.Parse(body);
            var text = json.RootElement.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts")[0].GetProperty("text").GetString();
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text.Trim();
            }
        }

        throw new InvalidOperationException(lastError ?? "пустой ответ");
    }

    private static string Trim(string body)
    {
        var flat = body.Replace('\n', ' ').Trim();
        return flat.Length > 220 ? flat[..220] : flat;
    }
}
