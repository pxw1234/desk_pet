using System;
using System.Collections.Generic;
using System.Linq;

namespace DeskPet.Models;

/// <summary>
/// Heuristic sentiment analysis on AI reply text. No API call — zero cost.
/// Maps emoji + keyword patterns to an emotion tag and a numeric mood delta.
/// Connects AI chat output → PetState.Mood → SpriteAnimator.CurrentState.
/// </summary>
public static class MoodEngine
{
    public enum Emotion { Neutral, Happy, Sad, Thinking, Excited }

    public sealed record EmotionResult(Emotion Emotion, int MoodDelta);

    private static readonly (string[] patterns, Emotion emo, int delta)[] Rules =
    {
        (new[]{ "🎉","🚀","⚡","🔥","🥳","🤩","😆","💥","✨","太好","太棒","超棒","厉害","完美","牛逼","🐱✨" },
         Emotion.Excited, 8),

        (new[]{ "😊","😄","😸","🥰","😍","❤️","👍","💕","🐱","喵喵","开心","喜欢","好呀","哈哈","嘿嘿","嘻嘻","真好","不错","棒棒","可爱","萌" },
         Emotion.Happy, 5),

        (new[]{ "😢","😭","😿","💔","😞","🥺","😔","难过","伤心","遗憾","对不起","抱歉","可惜","不行","没有" },
         Emotion.Sad, -5),

        (new[]{ "🤔","💭","🧐","嗯","呃","唔","想","思考","琢磨","研究","查","找","分析","了解","看看" },
         Emotion.Thinking, 1),

        // catch-all: neutral
        (new string[]{}, Emotion.Neutral, 1),
    };

    /// <summary>
    /// Analyse the AI reply text and return an emotion + mood delta.
    /// </summary>
    public static EmotionResult Analyse(string reply)
    {
        if (string.IsNullOrWhiteSpace(reply))
            return new EmotionResult(Emotion.Neutral, 0);

        foreach (var (patterns, emo, delta) in Rules)
        {
            if (patterns.Length == 0) continue; // skip catch-all
            if (patterns.Any(p => reply.Contains(p, StringComparison.Ordinal)))
                return new EmotionResult(emo, delta);
        }
        return new EmotionResult(Emotion.Neutral, 1);
    }

    /// <summary>Map an emotion tag to a sprite animation state name.</summary>
    public static string ToAnimationState(Emotion emotion) => emotion switch
    {
        Emotion.Excited => "happy",   // reuse happy frames for excitement
        Emotion.Happy => "happy",
        Emotion.Thinking => "thinking",
        Emotion.Sad => "idle",        // neutral/sad → idle (placeholder)
        _ => "idle",
    };
}
