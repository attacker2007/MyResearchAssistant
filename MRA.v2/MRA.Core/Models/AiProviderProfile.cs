namespace MRA.Core.Models;

public enum AiProviderKind
{
    Ollama,
    LmStudio,
    OpenAi,
    Gemini,
    OpenRouter,
    DeepSeek,
    Anthropic,
    CustomOpenAiCompatible
}

public sealed class AiProviderProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public AiProviderKind Kind { get; set; } = AiProviderKind.Ollama;
    public string BaseUrl { get; set; } = "http://localhost:11434";
    public string Model { get; set; } = "llama3.2";
    public string ApiKey { get; set; } = string.Empty;
    public bool IsLocal => Kind is AiProviderKind.Ollama or AiProviderKind.LmStudio;
    public bool IsDefault { get; set; }
    public double Temperature { get; set; } = 0.4;
    public int MaxTokens { get; set; } = 4096;

    public static AiProviderProfile CreatePreset(AiProviderKind kind) => kind switch
    {
        AiProviderKind.Ollama => new AiProviderProfile
        {
            Name = "Ollama (Local / LAN)",
            Kind = AiProviderKind.Ollama,
            BaseUrl = "http://localhost:11434",
            Model = "llama3.2"
        },
        AiProviderKind.LmStudio => new AiProviderProfile
        {
            Name = "LM Studio (Local / LAN)",
            Kind = AiProviderKind.LmStudio,
            BaseUrl = "http://localhost:1234/v1",
            Model = "local-model"
        },
        AiProviderKind.Gemini => new AiProviderProfile
        {
            Name = "Google Gemini",
            Kind = AiProviderKind.Gemini,
            BaseUrl = "https://generativelanguage.googleapis.com/v1beta/openai",
            Model = "gemini-2.5-flash"
        },
        AiProviderKind.OpenAi => new AiProviderProfile
        {
            Name = "OpenAI",
            Kind = AiProviderKind.OpenAi,
            BaseUrl = "https://api.openai.com/v1",
            Model = "gpt-4o-mini"
        },
        AiProviderKind.OpenRouter => new AiProviderProfile
        {
            Name = "OpenRouter",
            Kind = AiProviderKind.OpenRouter,
            BaseUrl = "https://openrouter.ai/api/v1",
            Model = "google/gemini-2.5-flash"
        },
        AiProviderKind.DeepSeek => new AiProviderProfile
        {
            Name = "DeepSeek",
            Kind = AiProviderKind.DeepSeek,
            BaseUrl = "https://api.deepseek.com/v1",
            Model = "deepseek-chat"
        },
        AiProviderKind.Anthropic => new AiProviderProfile
        {
            Name = "Anthropic Claude",
            Kind = AiProviderKind.Anthropic,
            BaseUrl = "https://api.anthropic.com/v1",
            Model = "claude-3-5-sonnet-latest"
        },
        _ => new AiProviderProfile
        {
            Name = "Custom OpenAI-Compatible",
            Kind = AiProviderKind.CustomOpenAiCompatible,
            BaseUrl = "http://localhost:8000/v1",
            Model = "default"
        }
    };
}
