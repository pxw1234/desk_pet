using System;

namespace DeskPet.Services;

/// <summary>
/// Canned replies used when the AI service is unavailable (design fallback, §4.8).
/// </summary>
public static class ReplyFallback
{
    private static readonly string[] Replie =
    {
        "喵～主人现在好像连不上我啦，先摸着键盘等我一会儿吧！🐾",
        "网络不在家喵…主人可以看看窗外，我在这里等你 😿",
        "呜喵，我现在有点困，等我打个盹醒来再陪你聊！💤",
        "AI 信号消失了喵！不过我在桌面上陪着你呢～",
        "嘻嘻，主人给我一点时间，我马上恢复元气！🐱✨",
        "喵喵检测到离线模式！但我的可爱没有离线哦～",
        "哎呀，服务器去抓小鱼干了，马上回来！🐟",
        "主人不要着急喵，重启一下我试试？设置里可以重连～",
    };

    private static readonly Random _rng = new();

    public static string RandomReply()
    {
        return Replie[_rng.Next(Replie.Length)];
    }
}
