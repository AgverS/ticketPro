using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using TicketPro.Api.Models;

namespace TicketPro.Api.Services;

public sealed class NeuralInsightsService
{
    private readonly HttpClient _httpClient;
    private readonly NeuralOptions _options;

    public NeuralInsightsService(HttpClient httpClient, IOptions<NeuralOptions> options)
    {
        _httpClient = httpClient;
        _options = options.Value;
    }

    public async Task<string> BuildEventInsightAsync(CityEvent cityEvent, IReadOnlyCollection<string> interests, CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled ||
            string.IsNullOrWhiteSpace(_options.ApiKey) ||
            string.IsNullOrWhiteSpace(_options.BaseUrl) ||
            string.IsNullOrWhiteSpace(_options.Model))
        {
            return BuildFallbackInsight(cityEvent, interests);
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{_options.BaseUrl.TrimEnd('/')}/chat/completions");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
            request.Content = JsonContent.Create(new ChatCompletionsRequest
            {
                Model = _options.Model,
                Temperature = 0.4m,
                Messages =
                [
                    new ChatMessage("system", "Ты помощник городской event-платформы. Дай краткий, деловой анализ события для участника на русском языке в 3-4 предложениях."),
                    new ChatMessage("user", BuildPrompt(cityEvent, interests))
                ]
            });

            using var response = await _httpClient.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();

            var payload = await response.Content.ReadFromJsonAsync<ChatCompletionsResponse>(cancellationToken: cancellationToken);
            var content = payload?.Choices.FirstOrDefault()?.Message.Content?.Trim();
            return string.IsNullOrWhiteSpace(content)
                ? BuildFallbackInsight(cityEvent, interests)
                : content;
        }
        catch
        {
            return BuildFallbackInsight(cityEvent, interests);
        }
    }

    private static string BuildPrompt(CityEvent cityEvent, IReadOnlyCollection<string> interests)
    {
        var interestsBlock = interests.Count == 0
            ? "интересы пользователя не указаны"
            : string.Join(", ", interests);

        return
            $"Событие: {cityEvent.Title}. Категория: {cityEvent.Category}. Формат: {cityEvent.Format}. " +
            $"Дата: {cityEvent.Date:dd.MM.yyyy} {cityEvent.Time}. Площадка: {cityEvent.Place}. " +
            $"Описание: {cityEvent.FullDescription}. Интересы пользователя: {interestsBlock}. " +
            "Оцени ценность события, кому оно подходит, и что важно проверить перед посещением.";
    }

    private static string BuildFallbackInsight(CityEvent cityEvent, IReadOnlyCollection<string> interests)
    {
        var matchesInterest = interests.Contains(cityEvent.Category, StringComparer.OrdinalIgnoreCase);
        var costHint = cityEvent.Price <= 0 ? "Событие бесплатное" : $"стоимость участия {cityEvent.Price:0} ₽";
        var approvalHint = cityEvent.RequiresApproval ? "требуется подтверждение заявки" : "регистрация подтверждается автоматически при наличии мест";
        var interestHint = matchesInterest
            ? "Категория совпадает с выбранными интересами."
            : "Категория не входит в отмеченные интересы, но событие может подойти по содержанию.";

        return $"{interestHint} {costHint}, {approvalHint}. " +
               $"Площадка: {cityEvent.Place}, формат: {cityEvent.Format}. " +
               $"Перед посещением стоит проверить вложенные документы, правила участия и дедлайн регистрации до {cityEvent.RegistrationDeadline:dd.MM.yyyy}.";
    }

    private sealed class ChatCompletionsRequest
    {
        [JsonPropertyName("model")]
        public string Model { get; set; } = string.Empty;

        [JsonPropertyName("temperature")]
        public decimal Temperature { get; set; }

        [JsonPropertyName("messages")]
        public List<ChatMessage> Messages { get; set; } = [];
    }

    private sealed class ChatMessage
    {
        public ChatMessage(string role, string content)
        {
            Role = role;
            Content = content;
        }

        [JsonPropertyName("role")]
        public string Role { get; set; }

        [JsonPropertyName("content")]
        public string Content { get; set; }
    }

    private sealed class ChatCompletionsResponse
    {
        [JsonPropertyName("choices")]
        public List<ChatChoice> Choices { get; set; } = [];
    }

    private sealed class ChatChoice
    {
        [JsonPropertyName("message")]
        public ChatMessage Message { get; set; } = new("assistant", string.Empty);
    }
}
