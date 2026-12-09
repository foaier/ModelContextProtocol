using System.Collections.Concurrent;

namespace TapdWeComMcpServer.Services;

/// <summary>
/// 将 Codex 任务编号映射回发起任务的企微会话，并在任务过期后清理记录。
/// </summary>
public sealed class WeComTaskRegistry
{
    /// <summary>
    /// 任务编号最多保留 24 小时，避免过期回调映射一直占用内存
    /// </summary>
    private static readonly TimeSpan TaskLifetime = TimeSpan.FromHours(24);

    /// <summary>
    /// 以任务编号为键，记录发起任务的企微会话及登记时间
    /// </summary>
    private readonly ConcurrentDictionary<string, PendingTask> _tasks = new(StringComparer.Ordinal);

    /// <summary>
    /// 登记任务与企微会话的映射，并清理已经过期的任务
    /// </summary>
    /// <param name="taskId">由企微接入处理器生成的任务编号。</param>
    /// <param name="chatId">发起任务的企微会话 ID。</param>
    public void Register(string taskId, string chatId)
    {
        // 新任务登记时顺带清理旧数据，不需要额外启动定时清理服务。
        RemoveExpiredTasks();
        _tasks[taskId] = new PendingTask(chatId, DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// 根据任务编号查找结果应发回的企微会话
    /// </summary>
    /// <param name="taskId">Codex 回传结果时提供的任务编号。</param>
    /// <param name="chatId">查找成功时返回的企微会话 ID；失败时为空字符串。</param>
    /// <returns>任务存在且未过期时返回 <see langword="true"/>。</returns>
    public bool TryGetChatId(string taskId, out string chatId)
    {
        if (_tasks.TryGetValue(taskId, out var task) && DateTimeOffset.UtcNow - task.CreatedAt <= TaskLifetime)
        {
            chatId = task.ChatId;
            return true;
        }

        // 过期任务不再允许回传；查找失败时即时删除对应记录。
        _tasks.TryRemove(taskId, out _);
        chatId = string.Empty;
        return false;
    }

    /// <summary>
    /// 删除已完成或已失败的任务映射
    /// </summary>
    /// <param name="taskId">要删除的任务编号。</param>
    public void Remove(string taskId) => _tasks.TryRemove(taskId, out _);

    /// <summary>
    /// 遍历任务映射，并移除超过保留期限的记录
    /// </summary>
    private void RemoveExpiredTasks()
    {
        var now = DateTimeOffset.UtcNow;
        // ConcurrentDictionary 支持任务登记与过期扫描并发进行。
        foreach (var (taskId, task) in _tasks)
        {
            if (now - task.CreatedAt > TaskLifetime)
            {
                _tasks.TryRemove(taskId, out _);
            }
        }
    }

    /// <summary>
    /// 一条尚待 Codex 回传结果的任务记录
    /// </summary>
    /// <param name="ChatId">企微会话 ID。</param>
    /// <param name="CreatedAt">任务登记时间，用于判断回传是否过期。</param>
    private sealed record PendingTask(string ChatId, DateTimeOffset CreatedAt);
}
