using System;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EasyTool.App.Services;
using EasyTool.Core.Apps;

namespace EasyTool.App.Views;

/// <summary>翻译：百度翻译 API，方向可切换，密钥 DPAPI 加密保存。</summary>
public partial class TranslateView : UserControl
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

    private readonly IAppContext _context;
    private bool _busy;

    public TranslateView(IAppContext context)
    {
        InitializeComponent();
        _context = context;

        var settings = _context.Data.Settings.Translate;
        AppIdBox.Text = settings.AppId;
        KeyBox.Text = SecretBox.Unprotect(settings.KeyProtected);
        KeyBox.IsEnabled = true;

        UpdateDirection();
        UpdateState();
        HideKey();
    }

    // ---------------------------------------------------------------- 方向 / 状态

    private string Direction => _context.Data.Settings.Translate.Direction;

    private void UpdateDirection()
    {
        DirChip.Content = Direction == "en2zh" ? "英 → 中" : "中 → 英";
    }

    private void UpdateState()
    {
        var configured = !string.IsNullOrWhiteSpace(_context.Data.Settings.Translate.AppId)
                         && !string.IsNullOrWhiteSpace(_context.Data.Settings.Translate.KeyProtected);

        StateText.Text = configured ? "已配置" : "未配置";
        StateText.Foreground = configured
            ? new SolidColorBrush(Color.FromRgb(0x22, 0xB0, 0x7D))
            : (Brush)FindResource("SubTextBrush");
    }

    private void Dir_Click(object sender, RoutedEventArgs e)
    {
        _context.Data.Settings.Translate.Direction = Direction == "en2zh" ? "zh2en" : "en2zh";
        _context.Data.Save();
        UpdateDirection();
        _context.Toast(Direction == "en2zh" ? "改为英译中" : "改为中译英");
    }

    private void Swap_Click(object sender, RoutedEventArgs e)
    {
        // 方向反过来，顺手把已有的输出换到输入框，方便回译
        var output = OutputText.Text;
        var direction = Direction == "en2zh" ? "zh2en" : "en2zh";
        _context.Data.Settings.Translate.Direction = direction;
        _context.Data.Save();
        UpdateDirection();

        if (!string.IsNullOrWhiteSpace(output))
        {
            InputBox.Text = output;
        }
    }

    private void Input_Changed(object sender, TextChangedEventArgs e)
    {
        InputHint.Visibility = string.IsNullOrEmpty(InputBox.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- 翻译

    private async void Translate_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;

        var text = InputBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            _context.Toast("先输入要翻译的文字");
            return;
        }

        var settings = _context.Data.Settings.Translate;
        var key = SecretBox.Unprotect(settings.KeyProtected);
        if (string.IsNullOrWhiteSpace(settings.AppId) || string.IsNullOrWhiteSpace(key))
        {
            CfgSheet.Visibility = Visibility.Visible;
            _context.Toast("先填 AppId 和密钥");
            return;
        }

        _busy = true;
        GoButton.Content = "翻译中…";
        GoButton.IsEnabled = false;

        try
        {
            var from = Direction == "en2zh" ? "en" : "zh";
            var to = Direction == "en2zh" ? "zh" : "en";
            var salt = DateTimeOffset.Now.ToUnixTimeSeconds().ToString();
            var sign = Md5(settings.AppId + text + salt + key);

            using var form = new FormUrlEncodedContent(new[]
            {
                new System.Collections.Generic.KeyValuePair<string, string>("q", text),
                new System.Collections.Generic.KeyValuePair<string, string>("from", from),
                new System.Collections.Generic.KeyValuePair<string, string>("to", to),
                new System.Collections.Generic.KeyValuePair<string, string>("appid", settings.AppId),
                new System.Collections.Generic.KeyValuePair<string, string>("salt", salt),
                new System.Collections.Generic.KeyValuePair<string, string>("sign", sign)
            });

            using var response = await Http.PostAsync("https://fanyi-api.baidu.com/api/trans/vip/translate", form);
            var body = await response.Content.ReadAsStringAsync();

            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;

            if (root.TryGetProperty("error_code", out var errorCode))
            {
                Show(ErrorText(errorCode.GetString() ?? string.Empty));
                return;
            }

            var builder = new StringBuilder();
            if (root.TryGetProperty("trans_result", out var results))
            {
                foreach (var item in results.EnumerateArray())
                {
                    if (builder.Length > 0) builder.AppendLine();
                    builder.Append(item.GetProperty("dst").GetString());
                }
            }

            var translated = builder.ToString();
            if (string.IsNullOrWhiteSpace(translated))
            {
                Show("没有拿到译文，稍后再试");
                return;
            }

            Show(translated);
            ClipboardHelper.TrySetText(translated);
            _context.Toast("译文已复制");
        }
        catch (Exception ex)
        {
            Show("网络请求失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
            GoButton.Content = "翻译";
            GoButton.IsEnabled = true;
        }
    }

    private void Show(string text)
    {
        OutputText.Text = text;
        OutputHint.Visibility = string.IsNullOrEmpty(text) ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string ErrorText(string code) => code switch
    {
        "52001" => "请求超时，请重试",
        "52002" => "系统错误，请重试",
        "52003" => "未授权用户，检查 AppId",
        "54000" => "必填参数为空",
        "54001" => "签名错误，检查密钥",
        "54003" => "访问频率受限，等一会再试",
        "54004" => "账户余额不足",
        "54005" => "长文本请求频繁，稍后再试",
        "58000" => "客户端 IP 非法",
        "58002" => "服务已关闭",
        _ => "翻译失败（错误码 " + code + "）"
    };

    private static string Md5(string text)
    {
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes(text));
        var builder = new StringBuilder(bytes.Length * 2);
        foreach (var b in bytes) builder.Append(b.ToString("x2"));
        return builder.ToString();
    }

    // ---------------------------------------------------------------- 配置

    private void Cfg_Click(object sender, RoutedEventArgs e)
    {
        CfgSheet.Visibility = CfgSheet.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    }

    private void CloseCfg_Click(object sender, MouseButtonEventArgs e) => CfgSheet.Visibility = Visibility.Collapsed;

    private void ToggleKey_Click(object sender, MouseButtonEventArgs e)
    {
        // TextBox 没有 PasswordBox 的遮罩能力，这里用字符替换做"隐藏"
        KeyBox.Foreground = KeyBox.Foreground is SolidColorBrush { Color: var c } && c == Colors.Transparent
            ? (Brush)FindResource("TextBrush")
            : Brushes.Transparent;
        ShowKeyLink.Text = KeyBox.Foreground is SolidColorBrush { Color: var color } && color == Colors.Transparent
            ? "显示"
            : "隐藏";
    }

    private void HideKey()
    {
        KeyBox.Foreground = Brushes.Transparent;
        ShowKeyLink.Text = "显示";
    }

    private void SaveCfg_Click(object sender, RoutedEventArgs e)
    {
        var appId = AppIdBox.Text.Trim();
        var key = KeyBox.Text.Trim();

        var settings = _context.Data.Settings.Translate;
        settings.AppId = appId;
        settings.KeyProtected = SecretBox.Protect(key);
        _context.Data.Save();

        UpdateState();

        if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(key))
        {
            _context.Toast("已保存，但还缺 AppId 或密钥");
            return;
        }

        CfgSheet.Visibility = Visibility.Collapsed;
        _context.Toast("配置已保存");
    }
}
