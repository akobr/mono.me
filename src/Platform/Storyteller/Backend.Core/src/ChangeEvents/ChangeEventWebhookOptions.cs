namespace _42.Platform.Storyteller.ChangeEvents;

// Section "ChangeEvents:Webhooks".
public class ChangeEventWebhookOptions
{
    public const int MaxAllowedPerProject = 100;

    public const int MinTimeoutSeconds = 1;
    public const int MaxTimeoutSeconds = 30;

    // The first attempt and the eight retries of the schedule: 30 s, 2 min, 10 min, 30 min, 1 h, 3 h, 6 h, 12 h (about
    // 23 hours).
    public const int MaxAllowedAttempts = 9;

    public const int MaxAllowedDisableAfterFailedDeliveries = 100;

    public const int MaxSecretGraceHours = 168;

    public const int MaxAllowedEventsPerDelivery = 500;

    public int MaxPerProject { get; set; } = 10;

    // Lifts the rules of https, port 443 and a public DNS host, for local work only.
    public bool AllowPrivateNetworks { get; set; }

    public int TimeoutSeconds { get; set; } = 10;

    public int MaxAttempts { get; set; } = 9;

    // Consecutive failed deliveries (pages that used up every attempt) after which an endpoint is disabled.
    public int DisableAfterFailedDeliveries { get; set; } = 5;

    // How long the previous secret keeps signing beside a rotated one.
    public int SecretGraceHours { get; set; } = 24;

    public int MaxEventsPerDelivery { get; set; } = 100;
}
