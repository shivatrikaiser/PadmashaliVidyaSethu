using System.ComponentModel.DataAnnotations;
using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2;
using Microsoft.Extensions.Options;

namespace PadmashaliVidyaSetu.Api.Services.Notifications;

/// <summary>
/// Firebase Cloud Messaging (push notifications). The service-account key is a secret: supply it through
/// user-secrets / an App Service setting (<c>Firebase__CredentialsJson</c>, the whole JSON on one line) or a file path
/// (<c>Firebase__CredentialsPath</c>). Without either, sending is switched off (the admin page says so).
/// </summary>
public class FirebaseOptions
{
    public const string Section = "Firebase";

    /// <summary>Contents of the Firebase service-account JSON key (Project settings → Service accounts).</summary>
    public string? CredentialsJson { get; set; }

    /// <summary>Alternative to <see cref="CredentialsJson"/>: path to the key file (outside the repository).</summary>
    public string? CredentialsPath { get; set; }

    /// <summary>
    /// The topic every app install subscribes to. Must match the app's build: "all" for production builds,
    /// "all-dev" for development builds - so test notifications never reach real members.
    /// </summary>
    [Required, RegularExpression("^[a-zA-Z0-9-_.~%]{1,100}$")]
    public string AllUsersTopic { get; set; } = "all";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(CredentialsJson) || !string.IsNullOrWhiteSpace(CredentialsPath);
}

/// <summary>The Firebase key is present but unusable (malformed JSON, missing file, wrong key type).</summary>
public sealed class PushConfigurationException(string message, Exception inner) : Exception(message, inner);

public interface IPushSender
{
    bool IsConfigured { get; }

    /// <summary>Sends a notification to every device subscribed to <paramref name="topic"/>; returns the FCM message id.</summary>
    Task<string> SendToTopicAsync(string topic, string title, string body, CancellationToken ct);
}

/// <summary>Sends through the Firebase Admin SDK. Android: high priority on the app's "pvs_general" channel, so the
/// notification pops up even when the app is closed; iOS: alert with sound.</summary>
public sealed class FirebasePushSender(IOptions<FirebaseOptions> options) : IPushSender
{
    /// <summary>Must match the channel the app creates (lib/services/push_notifications.dart).</summary>
    public const string AndroidChannelId = "pvs_general";

    private readonly FirebaseOptions _options = options.Value;
    private readonly Lock _gate = new();
    private FirebaseMessaging? _messaging;

    public bool IsConfigured => _options.IsConfigured;

    /// <summary>Created on first use. Not a Lazy: a failure (bad key) must not be cached, so fixing the App Service
    /// setting and retrying works without a restart.</summary>
    private FirebaseMessaging Messaging
    {
        get
        {
            if (_messaging is not null) return _messaging;
            lock (_gate)
            {
                if (_messaging is not null) return _messaging;
                try
                {
                    _messaging = CreateMessaging(_options);
                }
                catch (Exception e)
                {
                    throw new PushConfigurationException(
                        "The Firebase key on the server could not be read (Firebase__CredentialsJson / Firebase__CredentialsPath).", e);
                }
                return _messaging;
            }
        }
    }

    public async Task<string> SendToTopicAsync(string topic, string title, string body, CancellationToken ct)
    {
        var message = new Message
        {
            Topic = topic,
            Notification = new Notification { Title = title, Body = body },
            Data = new Dictionary<string, string> { ["type"] = "broadcast" },
            Android = new AndroidConfig
            {
                Priority = Priority.High,
                Notification = new AndroidNotification
                {
                    ChannelId = AndroidChannelId,
                    DefaultSound = true,
                    Priority = NotificationPriority.HIGH,
                    Icon = "ic_stat_notification",
                },
            },
            Apns = new ApnsConfig
            {
                Headers = new Dictionary<string, string> { ["apns-priority"] = "10" },
                Aps = new Aps { Sound = "default" },
            },
        };
        return await Messaging.SendAsync(message, ct);
    }

    private static FirebaseMessaging CreateMessaging(FirebaseOptions o)
    {
        var credential = !string.IsNullOrWhiteSpace(o.CredentialsJson)
            ? CredentialFactory.FromJson<ServiceAccountCredential>(o.CredentialsJson).ToGoogleCredential()
            : CredentialFactory.FromFile<ServiceAccountCredential>(o.CredentialsPath!).ToGoogleCredential();
        // A named app, so nothing else in the process can replace or reuse it.
        var app = FirebaseApp.GetInstance("pvs") ?? FirebaseApp.Create(new AppOptions { Credential = credential }, "pvs");
        return FirebaseMessaging.GetMessaging(app);
    }
}
