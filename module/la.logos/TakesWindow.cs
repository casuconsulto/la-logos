using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Logos.Core;

namespace CasuDeck.LaLogos
{
    // recent-takes recovery window (oz jan 1): every take
    // is saved brain-side before insertion; this is where
    // a take that inserted nowhere gets found again --
    // list, detail, copy, re-insert -- instead of hunting
    // the take json on disk. code-built like the overlay
    // (no xaml/baml in a collectible generation).
    internal sealed class TakesWindow : Window
    {
        private readonly Func<Task<BrainClient.TakesResult>>
            _fetch;
        private readonly Func<TakeRecord, Task<string>>
            _reinsert;
        private readonly ListBox _list;
        private readonly TextBox _detail;
        private readonly TextBlock _status;
        private readonly Button _copyButton;
        private readonly Button _reinsertButton;
        private TakeRecord[] _takes =
            Array.Empty<TakeRecord>();

        public TakesWindow(
            Func<Task<BrainClient.TakesResult>> fetch,
            Func<TakeRecord, Task<string>> reinsert)
        {
            _fetch = fetch;
            _reinsert = reinsert;
            Title = "la.logos takes";
            Width = 720;
            Height = 520;
            MinWidth = 480;
            MinHeight = 340;
            Background = Frozen("#FF121216");
            Foreground = Frozen("#FFF2F2F5");
            FontFamily = new FontFamily("Segoe UI");

            _list = new ListBox
            {
                Background = Frozen("#FF1A1A20"),
                Foreground = Frozen("#FFF2F2F5"),
                BorderBrush = Frozen("#FF33333D"),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 13,
            };
            _list.SelectionChanged += (s, e) =>
                ShowSelected();
            _list.MouseDoubleClick += (s, e) =>
                CopySelected();

            _detail = new TextBox
            {
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility =
                    ScrollBarVisibility.Auto,
                Background = Frozen("#FF1A1A20"),
                Foreground = Frozen("#FFF2F2F5"),
                BorderBrush = Frozen("#FF33333D"),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 13,
                Padding = new Thickness(8),
                Text = "loading takes…",
            };

            _status = new TextBlock
            {
                Foreground = Frozen("#FFB8B8C0"),
                FontSize = 12,
                Margin = new Thickness(0, 6, 0, 0),
                TextWrapping = TextWrapping.Wrap,
            };

            _copyButton = MakeButton("copy text");
            _copyButton.Click += (s, e) =>
                CopySelected();
            _reinsertButton =
                MakeButton("re-insert in 3s");
            _reinsertButton.Click += async (s, e) =>
                await ReinsertSelectedAsync();
            var refreshButton = MakeButton("refresh");
            refreshButton.Click += async (s, e) =>
                await RefreshAsync(null);
            var closeButton = MakeButton("close");
            closeButton.Click += (s, e) => Hide();

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 8, 0, 0),
            };
            buttons.Children.Add(_copyButton);
            buttons.Children.Add(_reinsertButton);
            buttons.Children.Add(refreshButton);
            buttons.Children.Add(closeButton);

            var root = new Grid
            {
                Margin = new Thickness(12),
            };
            root.RowDefinitions.Add(new RowDefinition
            {
                Height = new GridLength(1,
                    GridUnitType.Star),
            });
            root.RowDefinitions.Add(new RowDefinition
            {
                Height = new GridLength(150),
            });
            root.RowDefinitions.Add(new RowDefinition
            {
                Height = GridLength.Auto,
            });
            root.RowDefinitions.Add(new RowDefinition
            {
                Height = GridLength.Auto,
            });
            Grid.SetRow(_list, 0);
            Grid.SetRow(_detail, 1);
            _detail.Margin = new Thickness(0, 8, 0, 0);
            Grid.SetRow(buttons, 2);
            Grid.SetRow(_status, 3);
            root.Children.Add(_list);
            root.Children.Add(_detail);
            root.Children.Add(buttons);
            root.Children.Add(_status);
            Content = root;

            // close hides: the generation reuses the one
            // window, drain closes it for real.
            Closing += (s, e) =>
            {
                if (_reallyClose) return;
                e.Cancel = true;
                Hide();
            };
        }

        private bool _reallyClose;

        public void CloseForReal()
        {
            _reallyClose = true;
            Close();
        }

        private static Brush Frozen(string hex)
        {
            var brush = new SolidColorBrush(
                (Color)ColorConverter
                    .ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        private Button MakeButton(string label) =>
            new Button
            {
                Content = label,
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(0, 0, 8, 0),
                Background = Frozen("#FF26262F"),
                Foreground = Frozen("#FFF2F2F5"),
                BorderBrush = Frozen("#FF3ECF6E"),
                FontSize = 13,
            };

        public async Task ShowTakesAsync(
            string? selectTakeId)
        {
            if (!IsVisible) Show();
            Activate();
            await RefreshAsync(selectTakeId);
        }

        public async Task RefreshAsync(
            string? selectTakeId)
        {
            _status.Text = "loading takes…";
            var result = await _fetch();
            if (!result.Ok)
            {
                // named failure, not an empty list
                // pretending no takes exist.
                _status.Text =
                    "takes unavailable: " + result.Error;
                _detail.Text =
                    "the brain did not answer the takes " +
                    "request. takes are saved brain-side " +
                    "before insertion; once the brain is " +
                    "back, refresh lists them.";
                return;
            }
            _takes = result.Takes;
            _list.Items.Clear();
            var select = -1;
            for (var i = 0; i < _takes.Length; i++)
            {
                _list.Items.Add(
                    TakeRecovery.RowLabel(_takes[i]));
                if (_takes[i].Id == selectTakeId)
                    select = i;
            }
            if (_takes.Length == 0)
            {
                _detail.Text = "no takes yet.";
                _status.Text = "";
                UpdateButtons(null);
                return;
            }
            _list.SelectedIndex = select >= 0
                ? select : 0;
            _list.ScrollIntoView(_list.SelectedItem);
            _status.Text = _takes.Length +
                " recent takes, newest first. " +
                "double-click copies.";
        }

        private TakeRecord? Selected =>
            _list.SelectedIndex >= 0
                && _list.SelectedIndex < _takes.Length
                ? _takes[_list.SelectedIndex]
                : null;

        private void ShowSelected()
        {
            var take = Selected;
            _detail.Text = take == null
                ? ""
                : TakeRecovery.Detail(take);
            UpdateButtons(take);
        }

        private void UpdateButtons(TakeRecord? take)
        {
            var has = take != null && take.HasText;
            _copyButton.IsEnabled = has;
            _reinsertButton.IsEnabled = has;
        }

        private void CopySelected()
        {
            var take = Selected;
            if (take == null || !take.HasText) return;
            try
            {
                Clipboard.SetText(take.Text);
                _status.Text = "copied take " +
                    take.Id + " (" +
                    take.Text.Length + " chars).";
            }
            catch (Exception ex)
            {
                _status.Text =
                    "copy failed: " + ex.Message;
            }
        }

        private async Task ReinsertSelectedAsync()
        {
            var take = Selected;
            if (take == null || !take.HasText) return;
            // hide first: the insert target is whatever
            // the user clicks into during the countdown,
            // never this window.
            Hide();
            var outcome = await _reinsert(take);
            _status.Text = outcome;
        }
    }
}
