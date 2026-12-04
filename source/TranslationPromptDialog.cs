namespace Shiyi;

internal sealed class TranslationPromptDialog : Form
{
    internal const string NaturalChineseExample = "译成中文时，忠实原意，使用自然流畅的中文表达，按中文习惯调整语序，避免生硬直译；专业术语准确，保留原有段落，不添加原文没有的信息，只输出译文。";
    internal readonly PromptView View = new();
    public string PromptText => View.Prompt.Text.Trim();
    public TranslationPromptDialog(string text)
    {
        void Cancel() { DialogResult = DialogResult.Cancel; Close(); }
        FluentViews.Dialog(this, View, "附加翻译提示词", new Size(554, 410), Cancel);
        View.Prompt.MaxLength = TranslationOptions.MaxPromptLength;
        View.Example.Click += (_, _) => View.Prompt.Text = NaturalChineseExample;
        View.Clear.Click += (_, _) => View.Prompt.Clear();
        View.Cancel.Click += (_, _) => Cancel();
        View.Confirm.Click += (_, _) => { if (View.Confirm.IsEnabled) { DialogResult = DialogResult.OK; Close(); } };
        void Count()
        {
            int length = View.Prompt.Text.Length;
            View.Count.Text = $"{length} / {TranslationOptions.MaxPromptLength} 字符";
            View.Confirm.IsEnabled = length <= TranslationOptions.MaxPromptLength;
        }
        View.Prompt.TextChanged += (_, _) => Count();
        View.Prompt.Text = text; Count();
        Shown += (_, _) => { View.Prompt.Focus(); View.Prompt.CaretIndex = View.Prompt.Text.Length; };
    }
}
