using System.Runtime.InteropServices;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;

namespace Shiyi;

internal static class SpeechPlayback
{
    const int SvsFlagsAsync = 1;
    const int SvsfPurgeBeforeSpeak = 2;

    public static async Task SpeakAsync(string text, string? expectedLanguage, CancellationToken token)
    {
        string language = TextLanguage.SpeechLanguage(text, expectedLanguage);
        var voices = SpeechSynthesizer.AllVoices;
        string preferred = language switch { "zh-Hans" => "zh-CN", "zh-Hant" => "zh-TW", _ => language };
        string baseLanguage = language.Split('-')[0];
        var voice = voices.FirstOrDefault(candidate => candidate.Language.Equals(preferred, StringComparison.OrdinalIgnoreCase))
            ?? voices.FirstOrDefault(candidate => candidate.Language.Equals(language, StringComparison.OrdinalIgnoreCase))
            ?? voices.FirstOrDefault(candidate => candidate.Language.Split('-')[0].Equals(baseLanguage, StringComparison.OrdinalIgnoreCase));
        if (voice == null)
        {
            if (await TrySpeakWithSapiAsync(text, baseLanguage, token)) return;
            voice = SpeechSynthesizer.DefaultVoice ?? voices.FirstOrDefault();
        }
        if (voice == null)
            throw new InvalidOperationException("Windows 未安装可用的系统语音。可在 Windows 设置中添加语音包。");

        using var synth = new SpeechSynthesizer { Voice = voice };
        using var audio = await synth.SynthesizeTextToStreamAsync(text).AsTask(token);
        token.ThrowIfCancellationRequested();
        using var source = MediaSource.CreateFromStream(audio, audio.ContentType);
        using var player = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Speech };
        var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        player.MediaEnded += (_, _) => completed.TrySetResult(true);
        player.MediaFailed += (_, _) => completed.TrySetException(new IOException("无法播放朗读音频。"));
        player.Source = source;
        player.Play();
        try { await completed.Task.WaitAsync(token); }
        finally { try { player.Pause(); } catch { } }
    }

    static Task<bool> TrySpeakWithSapiAsync(string text, string baseLanguage, CancellationToken token) => Task.Run(() =>
    {
        var type = Type.GetTypeFromProgID("SAPI.SpVoice");
        if (type == null) return false;
        object? instance = null;
        try
        {
            instance = Activator.CreateInstance(type);
            if (instance == null) return false;
            dynamic voice = instance;
            dynamic tokens = voice.GetVoices();
            int count = (int)tokens.Count;
            object? matched = null;
            for (int i = 0; i < count; i++)
            {
                dynamic candidate = tokens.Item(i);
                string desc = (string?)candidate.GetDescription() ?? "";
                string langAttr = "";
                try { langAttr = (string?)candidate.GetAttribute("Language") ?? ""; } catch { }
                if (MatchesSapiLanguage(baseLanguage, langAttr, desc)) { matched = candidate; break; }
            }
            if (matched == null) return false;
            voice.Voice = matched;
            voice.Speak(text, SvsFlagsAsync | SvsfPurgeBeforeSpeak);
            while (!voice.WaitUntilDone(80))
            {
                if (token.IsCancellationRequested)
                {
                    voice.Speak("", SvsFlagsAsync | SvsfPurgeBeforeSpeak);
                    token.ThrowIfCancellationRequested();
                }
            }
            return true;
        }
        catch (OperationCanceledException) { throw; }
        catch { return false; }
        finally
        {
            if (instance != null && Marshal.IsComObject(instance))
                try { Marshal.ReleaseComObject(instance); } catch { }
        }
    }, token);

    internal static bool MatchesSapiLanguage(string baseLanguage, string langAttr, string description) => baseLanguage switch
    {
        "en" => langAttr.Equals("409", StringComparison.OrdinalIgnoreCase) || langAttr.Equals("809", StringComparison.OrdinalIgnoreCase)
            || description.Contains("English", StringComparison.OrdinalIgnoreCase),
        "zh" => langAttr.Equals("804", StringComparison.OrdinalIgnoreCase) || langAttr.Equals("404", StringComparison.OrdinalIgnoreCase)
            || description.Contains("Chinese", StringComparison.OrdinalIgnoreCase),
        "ja" => langAttr.Equals("411", StringComparison.OrdinalIgnoreCase) || description.Contains("Japanese", StringComparison.OrdinalIgnoreCase),
        "ko" => langAttr.Equals("412", StringComparison.OrdinalIgnoreCase) || description.Contains("Korean", StringComparison.OrdinalIgnoreCase),
        _ => false
    };
}
