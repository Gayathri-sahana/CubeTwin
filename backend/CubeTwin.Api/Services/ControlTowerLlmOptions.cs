namespace CubeTwin.Api.Services;

/// <summary>
/// Configuration for optional Gemini LLM enhancement in the AI Control Tower.
/// Store ApiKey in .NET user-secrets locally or environment variables in deployment.
/// </summary>
public class ControlTowerLlmOptions
{
    public const string SectionName = "ControlTowerLlm";

    public bool Enabled { get; set; } = false;
    public string Provider { get; set; } = "Gemini";
    public string Model { get; set; } = "gemini-2.5-flash";
    public string ApiKey { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 10;
}
