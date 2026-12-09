using System;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace QuickLook.Plugin.ImageViewer.LiveText
{
    /// <summary>
    /// 图片/PDF 面板共用的左上角状态徽标：
    /// Show 后淡入，几秒自动淡出（正常 2.5 秒，失败驻留 5 秒）；
    /// 宿主把左上角悬停转发给 SetHover(true) 时常驻显示，离开再淡出。
    /// 浅底深字、2px 方角，不带图标。
    /// </summary>
    public partial class StatusBadge : UserControl
    {
        private readonly DispatcherTimer _fadeTimer = new DispatcherTimer();
        private string _lastMessage;
        private bool _hovered;

        public StatusBadge()
        {
            InitializeComponent();
            _fadeTimer.Tick += (s, e) =>
            {
                _fadeTimer.Stop();
                if (!_hovered) Fade(0d);
            };
        }

        /// <summary>最近一次显示的状态文本（冒烟工具断言用）。</summary>
        public string Message => _lastMessage;

        public void Show(string message, bool sticky = false)
        {
            if (string.IsNullOrEmpty(message)) return;
            _lastMessage = message;
            text.Text = message;
            Fade(1d);
            _fadeTimer.Stop();
            _fadeTimer.Interval = TimeSpan.FromSeconds(sticky ? 5d : 2.5d);
            _fadeTimer.Start();
        }

        /// <summary>宿主面板鼠标进入/离开左上角热区时转发。</summary>
        public void SetHover(bool inside)
        {
            if (inside == _hovered) return;
            _hovered = inside;
            if (inside)
            {
                _fadeTimer.Stop();
                if (!string.IsNullOrEmpty(_lastMessage))
                {
                    text.Text = _lastMessage;
                    Fade(1d);
                }
            }
            else
            {
                Fade(0d);
            }
        }

        private void Fade(double to)
        {
            BeginAnimation(OpacityProperty, new DoubleAnimation(to,
                TimeSpan.FromMilliseconds(to > 0.5 ? 120 : 250)));
        }
    }
}
