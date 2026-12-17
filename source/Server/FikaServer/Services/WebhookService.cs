using FikaServer.Models.Fika.Config;
using FikaServer.Models.Webhook;
using Spectre.Console;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using System.Threading.Channels;

namespace FikaServer.Services;

[Injectable(InjectionType.Singleton)]
public class WebhookService(ISptLogger<WebhookService> logger, FikaServerConfig fikaServerConfig)
{
    // 外部 webhook 不可达时不能按默认的 100 秒拖住启动/收尾路径。
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(5);
    private readonly HttpClient _httpClient = new() { Timeout = RequestTimeout };
    private readonly Channel<string> _queue = Channel.CreateBounded<string>(new BoundedChannelOptions(100)
    {
        // Wait 模式下 TryWrite 在满时返回 false，调用方可计数并记录丢弃。
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = true,
        SingleWriter = false
    });
    private long _droppedMessages;
    private int _consumerStarted;
    private bool _verified;

    private FikaWebhookConfig WebhookConfig
    {
        get
        {
            return fikaServerConfig.Server.Webhook;
        }
    }

    public async Task<bool> VerifyWebhook()
    {
        if (!WebhookConfig.Enabled)
        {
            return false;
        }

        var webhookUrl = WebhookConfig.Url;
        if (string.IsNullOrWhiteSpace(webhookUrl))
        {
            logger.Error("Webhook URL is null or empty.");
            return false;
        }

        Uri url;
        try
        {
            url = new Uri(webhookUrl);
        }
        catch (UriFormatException ex)
        {
            logger.Error($"Unable to parse url: {webhookUrl}", ex);
            return false;
        }

        var message = new DiscordWebhook(WebhookConfig.Name, WebhookConfig.AvatarURL, "Server started");
        HttpResponseMessage? response = null;
        try
        {
            response = await _httpClient.PostAsJsonAsync(url, message);
            response.EnsureSuccessStatusCode();
            _verified = true;
            logger.LogWithColor("Fika webhook verified", Color.Green);
            return true;
        }
        catch (HttpRequestException ex)
        {
            logger.Error($"HTTP request failed for webhook URL: {webhookUrl}", ex);
        }
        catch (TaskCanceledException ex)
        {
            logger.Error($"HTTP request timed out for webhook URL: {webhookUrl}", ex);
        }
        catch (Exception ex)
        {
            logger.Error($"Unexpected error sending webhook to URL: {webhookUrl}", ex);
        }
        finally
        {
            response?.Dispose();
        }

        return false;
    }

    public async Task SendWebhookMessage(string message)
    {
        if (!WebhookConfig.Enabled)
        {
            return;
        }

        if (!_verified)
        {
            logger.Error("A webhook broadcast was attempted when it's not verified or disabled.");
            return;
        }

        var webhookMessage = new DiscordWebhook(WebhookConfig.Name, WebhookConfig.AvatarURL, message);
        HttpResponseMessage? response = null;
        try
        {
            response = await _httpClient.PostAsJsonAsync(WebhookConfig.Url, webhookMessage);
            response.EnsureSuccessStatusCode();
        }
        catch (HttpRequestException ex)
        {
            logger.Error("HTTP request failed for webhook", ex);
        }
        catch (TaskCanceledException ex)
        {
            logger.Error("HTTP request timed out for webhook", ex);
        }
        catch (Exception ex)
        {
            logger.Error("Unexpected error sending webhook", ex);
        }
        finally
        {
            response?.Dispose();
        }
    }

    /// <summary>
    /// 将 webhook 交给有界的后台队列，不阻塞建房/关房/离开路径。
    /// 队列满时丢弃并计数，避免外部网络故障时无限堆积或产生
    /// 无人观察的异常。
    /// </summary>
    public void QueueWebhookMessage(string message)
    {
        if (!WebhookConfig.Enabled)
        {
            return;
        }

        if (Interlocked.Exchange(ref _consumerStarted, 1) == 0)
        {
            _ = ConsumeQueueAsync();
        }

        if (!_queue.Writer.TryWrite(message))
        {
            var dropped = Interlocked.Increment(ref _droppedMessages);
            if (dropped == 1 || dropped % 100 == 0)
            {
                logger.Warning($"Webhook queue is full; dropped {dropped} message(s)");
            }
        }
    }

    private async Task ConsumeQueueAsync()
    {
        try
        {
            await foreach (var message in _queue.Reader.ReadAllAsync())
            {
                try
                {
                    await SendWebhookMessage(message);
                }
                catch (Exception exception)
                {
                    logger.Error("Unexpected error sending queued webhook", exception);
                }
            }
        }
        catch (Exception exception)
        {
            logger.Error("Webhook queue consumer stopped unexpectedly", exception);
        }
    }
}
