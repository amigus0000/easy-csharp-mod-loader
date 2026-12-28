using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("Easy C# Mod Loader for People Playground")]
[assembly: AssemblyProduct("Easy C# Mod Loader")]
[assembly: AssemblyCompany("AMIGUS")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.7.2")]

namespace EasyModLoader.Setup
{
    internal static class Program
    {
        /// <summary>Without arguments a window; "/quiet [/remove] [/game folder]" for scripts.</summary>
        [STAThread]
        private static int Main(string[] args)
        {
            if (!args.Contains("/quiet"))
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new Window());
                return 0;
            }
            int at = Array.IndexOf(args, "/game");
            string game = at >= 0 && at + 1 < args.Length ? args[at + 1] : Installer.FindGame();
            try
            {
                if (!Installer.IsGame(game)) return 2;
                if (args.Contains("/remove")) Installer.Remove(game); else Installer.Install(game);
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
    }

    /// <summary>One picture, one sentence, one button.</summary>
    internal sealed class Window : Form
    {
        private static readonly bool Russian = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru";
        private static string Say(string en, string ru) => Russian ? ru : en;

        private readonly Label status = new Label { TextAlign = ContentAlignment.TopCenter, ForeColor = Color.FromArgb(90, 90, 90) };
        private readonly BigButton button = new BigButton();
        private readonly LinkLabel other = new LinkLabel { TextAlign = ContentAlignment.MiddleCenter, LinkColor = Color.Gray, ActiveLinkColor = Color.Black, LinkBehavior = LinkBehavior.HoverUnderline };
        private string game;
        private Action press, second;

        public Window()
        {
            Text = "Easy C# Mod Loader";
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            ClientSize = new Size(400, 430);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            Font = new Font("Segoe UI", 10f);
            Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);

            var picture = new PictureBox { Image = Image.FromStream(Installer.Resource("logo.png")), SizeMode = PictureBoxSizeMode.Zoom, Bounds = new Rectangle(60, 24, 280, 222) };
            status.Bounds = new Rectangle(30, 262, 340, 72);
            button.Bounds = new Rectangle(90, 340, 220, 44);
            other.Bounds = new Rectangle(90, 392, 220, 24);
            Controls.AddRange(new Control[] { picture, status, button, other });
            button.Click += (_, __) => press?.Invoke();
            other.LinkClicked += (_, __) => second?.Invoke();
            game = Installer.FindGame();
            Look();
        }

        private void Show(string text, string label, Action action, string link = null, Action linked = null)
        {
            status.Text = text;
            button.Text = label;
            button.Enabled = action != null;
            press = action;
            other.Text = link ?? "";
            second = linked;
        }

        private void Look()
        {
            if (game == null)
            {
                Show(Say("People Playground was not found by itself.\nShow where it is.", "People Playground не нашлась сама.\nПокажите, где она лежит."), Say("Choose the folder", "Выбрать папку"), Choose);
                return;
            }
            string have = Installer.Installed(game), own = Installer.OwnVersion();
            if (have == null)
                Show(Say("C# mods for People Playground,\nchecked and kept in a sandbox.\n", "C#-моды для People Playground:\nс проверкой и песочницей.\n") + Short(game), Say("Install", "Установить"), Install, Say("Other folder", "Другая папка"), Choose);
            else if (new Version(have) < new Version(own))
                Show(Say("Version " + have + " is installed, this is " + own + ".", "Установлена версия " + have + ", здесь " + own + "."), Say("Update", "Обновить"), Install, Say("Remove the loader", "Удалить загрузчик"), Remove);
            else
                Show(Say("Version " + have + " is installed.\nIt keeps itself up to date.", "Версия " + have + " установлена.\nОбновляется она сама."), Say("Repair", "Починить"), Install, Say("Remove the loader", "Удалить загрузчик"), Remove);
        }

        // On one line: something in the middle makes way, the drive and the end stay.
        private string Short(string path)
        {
            string text = path;
            for (int keep = path.Length - 8; keep > 20 && TextRenderer.MeasureText(text, status.Font).Width > status.Width - 10; keep--) text = path.Substring(0, 7) + "..." + path.Substring(path.Length - keep);
            return text;
        }

        private void Choose()
        {
            using (var dialog = new OpenFileDialog { Title = "People Playground.exe", Filter = "People Playground|People Playground.exe", CheckFileExists = true })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                string folder = Path.GetDirectoryName(dialog.FileName);
                if (Installer.IsGame(folder)) game = folder;
                else MessageBox.Show(this, Say("This is not the folder of the game.", "Это не папка игры."), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                Look();
            }
        }

        private async void Install()
        {
            if (!NotRunning()) return;
            await Work(Say("Installing...", "Устанавливаю..."), () => Installer.Install(game), () =>
            {
                string rival = Installer.HasRival(game) ? Say("\nRE_PPG is installed too. Remove it: two loaders get in each other's way.", "\nУстановлен и RE_PPG. Удалите его: два загрузчика мешают друг другу.") : "";
                Show(Say("Done! In the game open \"mods\" and press \"Add mod\".", "Готово! В игре откройте \"mods\" и нажмите \"Добавить мод\".") + rival, Say("Play", "Играть"), () =>
                {
                    Process.Start(new ProcessStartInfo("steam://rungameid/1118200") { UseShellExecute = true });
                    Close();
                }, Say("Close", "Закрыть"), Close);
            });
        }

        private async void Remove()
        {
            if (!NotRunning() || MessageBox.Show(this, Say("Remove the loader? Your mods stay in the Mods folder.", "Удалить загрузчик? Ваши моды останутся в папке Mods."), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            await Work(Say("Removing...", "Удаляю..."), () => Installer.Remove(game), () =>
                Show(Say("The loader has been removed.\nThe files of the game are as they were.", "Загрузчик удалён.\nФайлы игры такие же, как были."), Say("Close", "Закрыть"), Close, Say("Install again", "Установить снова"), Look));
        }

        private bool NotRunning()
        {
            if (!Installer.IsRunning(game)) return true;
            MessageBox.Show(this, Say("Close the game first.", "Сначала закройте игру."), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        private async Task Work(string text, Action work, Action done)
        {
            Show(text, "...", null);
            try
            {
                await Task.Run(work);
                done();
            }
            catch (Exception e)
            {
                MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                Look();
            }
        }
    }

    internal sealed class BigButton : Button
    {
        private bool over;

        public BigButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            FlatStyle = FlatStyle.Flat;
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI Semibold", 11f);
        }

        protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent.BackColor);
            var area = new Rectangle(0, 0, Width - 1, Height - 1);
            int d = Height / 3;
            using (var shape = new GraphicsPath())
            {
                shape.AddArc(area.X, area.Y, d, d, 180, 90);
                shape.AddArc(area.Right - d, area.Y, d, d, 270, 90);
                shape.AddArc(area.Right - d, area.Bottom - d, d, d, 0, 90);
                shape.AddArc(area.X, area.Bottom - d, d, d, 90, 90);
                shape.CloseFigure();
                using (Brush fill = !Enabled ? new SolidBrush(Color.LightGray) : over ? new LinearGradientBrush(area, Color.FromArgb(0xE8, 0x74, 0x3B), Color.FromArgb(0xCE, 0x37, 0x4B), 0f) : (Brush)new SolidBrush(Color.Black))
                    e.Graphics.FillPath(fill, shape);
            }
            TextRenderer.DrawText(e.Graphics, Text, Font, area, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
}
