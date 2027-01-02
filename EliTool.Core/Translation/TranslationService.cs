#nullable enable

namespace EliTool.Core.Translation;

/// <summary>
/// 翻译服务：校验请求、构建提示词并委托 <see cref="TranslationEngineClient"/> 发送。
/// 单引擎调用 <see cref="TranslateAsync"/>；多引擎批量调用 <see cref="TranslateBatchAsync"/> 时最多同时进行 2 个请求。
/// 所有结果（包括取消与超时）都通过 <see cref="TranslationOutcome"/> 返回，不向调用方抛出网络异常。
/// </summary>
public sealed class TranslationService
{
    /// <summary>同时进行中的翻译引擎请求数上限。</summary>
    public const int MaxConcurrentEngines = 2;

    /// <summary>默认超时秒数。</summary>
    public const int DefaultTimeoutSeconds = TranslationEngineClient.DefaultTimeoutSeconds;

    private readonly TranslationEngineClient _client;

    /// <summary>用给定的 <see cref="HttpClient"/> 创建服务（测试可传入带假 handler 的 HttpClient）。</summary>
    public TranslationService(HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _client = new TranslationEngineClient(httpClient);
    }

    /// <summary>用已有客户端创建服务。</summary>
    public TranslationService(TranslationEngineClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    /// <summary>
    /// 翻译一段文本：先校验请求与引擎配置，再发送 system/user 两条 chat 消息并解析 assistant 文本。
    /// 一个引擎失败只影响本次结果，不抛出异常。
    /// </summary>
    public async Task<TranslationOutcome> TranslateAsync(
        TranslationEngineConfig? config,
        TranslationRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            return TranslationOutcome.Fail(TranslationErrorKind.InvalidRequest, "翻译请求不能为空。");
        }

        string? requestError = TranslationPromptBuilder.ValidateRequest(request);
        if (requestError is not null)
        {
            TranslationErrorKind kind = string.IsNullOrWhiteSpace(request.Text)
                ? TranslationErrorKind.EmptyInput
                : TranslationErrorKind.InvalidRequest;
            return TranslationOutcome.Fail(kind, requestError);
        }

        string? configError = TranslationEngineClient.ValidateConfig(config);
        if (configError is not null)
        {
            return TranslationOutcome.Fail(TranslationErrorKind.InvalidConfiguration, configError);
        }

        IReadOnlyList<TranslationChatMessage> messages = TranslationPromptBuilder.BuildMessages(request);
        return await _client.SendAsync(config!, messages, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 对同一请求并行调用多个引擎，结果顺序与 <paramref name="configs"/> 一致；
    /// 同时最多 <see cref="MaxConcurrentEngines"/> 个请求在途，其余排队。单个引擎失败不影响其他引擎。
    /// </summary>
    public async Task<IReadOnlyList<TranslationOutcome>> TranslateBatchAsync(
        IReadOnlyList<TranslationEngineConfig> configs,
        TranslationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configs);
        ArgumentNullException.ThrowIfNull(request);
        var outcomes = new TranslationOutcome[configs.Count];
        if (configs.Count == 0)
        {
            return outcomes;
        }

        using var gate = new SemaphoreSlim(MaxConcurrentEngines, MaxConcurrentEngines);
        var tasks = new Task[configs.Count];
        for (int index = 0; index < configs.Count; index++)
        {
            tasks[index] = RunOneAsync(index);
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return outcomes;

        async Task RunOneAsync(int index)
        {
            bool acquired = false;
            try
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                acquired = true;
                outcomes[index] = await TranslateAsync(configs[index], request, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                outcomes[index] = TranslationOutcome.Fail(TranslationErrorKind.Canceled, "已取消翻译。");
            }
            catch (Exception)
            {
                outcomes[index] = TranslationOutcome.Fail(TranslationErrorKind.Network, "翻译请求发生未预期的错误。");
            }
            finally
            {
                if (acquired)
                {
                    gate.Release();
                }
            }
        }
    }
}
