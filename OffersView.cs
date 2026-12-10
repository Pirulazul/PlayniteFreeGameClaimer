// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using static PlayniteFreeGameClaimer.Labels;

namespace PlayniteFreeGameClaimer
{
    internal sealed class OffersView : UserControl
    {
        private readonly DataGrid grid;
        private readonly TextBlock status;
        private readonly Button refresh, refreshAll, confirm, link, login, saveCode, copyCode, redeem, confirmCode, linkTarget;
        private readonly ComboBox filter;
        private readonly ComboBox accounts;
        private readonly CheckBox hideOwned;
        private readonly Claimer plugin;
        private Ledger ledger;
        private Preferences settings;
        private bool busy;

        private sealed class Row
        {
            public Cycle Cycle { get; set; }
            public string Title => Cycle.Offer.Title;
            public string Store => Shop(Cycle.Store);
            public string Destination { get; set; }
            public string Ownership { get; set; }
            public string Type => Cycle.Offer.Category == Category.Dlc ? "DLC" : T("Juego", "Game");
            public string State { get; set; }
            public string Start => Cycle.Offer.Start?.ToLocalTime().ToString("g") ?? "—";
            public string End => (Cycle.Closed ?? Cycle.Offer.End)?.ToLocalTime().ToString("g") ?? "—";
        }

        public OffersView(Claimer plugin)
        {
            this.plugin = plugin;
            var layout = new DockPanel { Margin = new Thickness(18) };
            Content = layout;
            var toolbar = new WrapPanel();
            DockPanel.SetDock(toolbar, Dock.Top);
            layout.Children.Add(toolbar);

            refresh = Button(toolbar, T("Comprobar", "Check"), async () => await plugin.Run());
            refreshAll = Button(toolbar, T("Comprobar todos", "Check all"), async () => await plugin.Run(checkAll: true));
            Button(toolbar, T("Ajustes", "Settings"), plugin.OpenSettings);
            Button(toolbar, T("Abrir en tienda", "Open store offer"), () =>
            {
                if (grid.SelectedItem is Row row) plugin.OpenOffer(row.Cycle);
            });
            confirm = Button(toolbar, T("Marcar / desmarcar reclamación", "Toggle claimed"), () =>
            {
                if (grid.SelectedItem is Row row) plugin.Confirm(row.Cycle);
            });
            link = Button(toolbar, T("Vincular sesión de Steam", "Link Steam session"), async () => await plugin.LinkSteam(false));
            accounts = new ComboBox { ItemsSource = Enum.GetValues(typeof(Store)).Cast<Store>().Select(Shop), SelectedIndex = 0,
                Margin = new Thickness(0, 3, 5, 3), MinWidth = 100 };
            toolbar.Children.Add(accounts);
            login = Button(toolbar, T("Abrir cuenta", "Open account"), async () => await plugin.OpenAccount((Store)accounts.SelectedIndex));
            linkTarget = Button(toolbar, T("Vincular ficha de destino", "Link destination product"), async () => await EnterTarget());
            saveCode = Button(toolbar, T("Guardar código", "Save code"), EnterCode);
            copyCode = Button(toolbar, T("Copiar código", "Copy code"), () => { if (grid.SelectedItem is Row row) plugin.CopyCode(row.Cycle); });
            redeem = Button(toolbar, T("Abrir canje", "Open redemption"), () => { if (grid.SelectedItem is Row row) plugin.Redeem(row.Cycle); });
            confirmCode = Button(toolbar, T("Confirmar canje", "Confirm redemption"), () => { if (grid.SelectedItem is Row row) plugin.ConfirmCode(row.Cycle); });

            filter = new ComboBox { ItemsSource = new[] { T("Todas", "All offers"), T("Pendientes", "Pending"), T("Historial", "History"), T("Próximas", "Upcoming") },
                SelectedIndex = 0, Margin = new Thickness(0, 3, 8, 3), MinWidth = 110 };
            toolbar.Children.Add(filter);
            filter.SelectionChanged += (_, __) => Rows();
            hideOwned = new CheckBox { Content = T("Ocultar en propiedad", "Hide owned"), VerticalAlignment = VerticalAlignment.Center };
            hideOwned.Checked += (_, __) => Rows();
            hideOwned.Unchecked += (_, __) => Rows();
            toolbar.Children.Add(hideOwned);

            status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
            DockPanel.SetDock(status, Dock.Top);
            layout.Children.Add(status);
            grid = new DataGrid { IsReadOnly = true, CanUserAddRows = false, AutoGenerateColumns = false, SelectionMode = DataGridSelectionMode.Single };
            Column(T("Oferta", "Offer"), nameof(Row.Title), true);
            Column(T("Tienda", "Store"), nameof(Row.Store));
            Column(T("Destino", "Destination"), nameof(Row.Destination));
            Column(T("Propiedad", "Ownership"), nameof(Row.Ownership));
            Column(T("Categoría", "Category"), nameof(Row.Type));
            Column(T("Estado", "Status"), nameof(Row.State));
            Column(T("Inicio", "Starts"), nameof(Row.Start));
            Column(T("Fin", "Ends"), nameof(Row.End));
            layout.Children.Add(grid);
            grid.SelectionChanged += (_, __) => SelectionChanged();
        }

        public void Show(Ledger history, Preferences preferences, bool running, string message, Dictionary<Store, string> checks)
        {
            ledger = history;
            settings = preferences;
            busy = running;
            refresh.IsEnabled = refreshAll.IsEnabled = !busy;
            link.IsEnabled = login.IsEnabled = !busy && history != null;
            var session = history?.SteamPaused == true ? T("Steam · sesión en pausa", "Steam · session paused") :
                history?.SteamAccount != null ? T("Steam · cuenta vinculada", "Steam · account linked") :
                T("Steam · sin vincular", "Steam · unlinked");
            status.Text = string.Join(Environment.NewLine, new[] { message, session }
                .Concat(checks.Where(e => preferences.Stores[e.Key].Mode != Mode.Disabled)
                .Select(p => Shop(p.Key) + " · " + p.Value)).Where(s => !string.IsNullOrEmpty(s)));
            Rows();
        }

        private void Rows()
        {
            if (grid == null || settings == null) return;
            var selected = (grid.SelectedItem as Row)?.Cycle.Id;
            var now = DateTimeOffset.UtcNow;
            var rows = new List<Row>();
            foreach (var cycle in ledger?.Cycles ?? Enumerable.Empty<Cycle>())
            {
                var options = settings.Stores[cycle.Store];
                var closed = cycle.Closed.HasValue || cycle.Offer.End <= now;
                var upcoming = cycle.Offer.Start > now && !closed;
                var codePending = !cycle.CodeRedeemed && !string.IsNullOrEmpty(cycle.EncryptedCode);
                if (!closed && !codePending && (options.Mode == Mode.Disabled || !options.Includes(cycle.Offer.Category) ||
                    (upcoming && !options.Upcoming))) continue;

                var owned = plugin.IsOwned(cycle);
                var acquired = cycle.OtherStoreClaimed || (cycle.ClaimedAutomatically && cycle.OwnedBy == ledger.SteamAccount);
                var pending = codePending || (!closed && !upcoming && !owned && !acquired && !cycle.ConfirmedManually && !cycle.CodeRedeemed);
                if (hideOwned.IsChecked == true && owned) continue;
                if ((filter.SelectedIndex == 1 && !pending) || (filter.SelectedIndex == 2 && !closed && pending) ||
                    (filter.SelectedIndex == 2 && upcoming) || (filter.SelectedIndex == 3 && !upcoming)) continue;

                string state;
                if (cycle.CodeRedeemed) state = T("Canje confirmado manualmente", "Redemption confirmed manually");
                else if (codePending) state = T("Código pendiente de canje", "Code awaiting redemption");
                else if (cycle.ConfirmedManually) state = T("Marcada como reclamada", "Marked claimed");
                else if (acquired) state = T("Reclamada automáticamente", "Claimed automatically");
                else if (owned) state = T("Ya en propiedad", "Already owned");
                else if (closed) state = T("Finalizada", "Ended");
                else if (upcoming) state = T("Próxima", "Upcoming");
                else if (cycle.RequestedSteamClaim) state = T("Revisar en Steam", "Check on Steam");
                else if (cycle.Store == Store.Prime && cycle.Offer.DeliveryClaimed)
                    state = PrimeFeed.UsesCode(cycle.Offer.Destination) ? T("Código por recuperar", "Code to recover") :
                        T("Reclamada en Amazon · destino sin verificar", "Claimed on Amazon · destination unverified");
                else if (cycle.RequestedPrimeClaim || cycle.RequestedIndieClaim || cycle.RequestedGogClaim)
                    state = T("Revisar en tienda", "Check at store");
                else if (plugin.IsAvailable(cycle)) state = T("Disponible para reclamar", "Available to claim");
                else state = T("Propiedad sin verificar", "Ownership unverified");

                rows.Add(new Row
                {
                    Cycle = cycle, State = state,
                    Destination = cycle.Store == Store.Prime ? Target(cycle.Offer.Destination) : Shop(cycle.Store),
                    Ownership = owned || acquired ? T("En propiedad", "Owned") :
                        plugin.IsAvailable(cycle) ? T("Sin licencia en la cuenta", "Not owned by account") :
                        T("Sin verificar", "Unverified")
                });
            }
            var ordered = rows.OrderBy(r => r.Cycle.Closed.HasValue || r.Cycle.Offer.End <= now)
                .ThenByDescending(r => r.Cycle.Closed ?? r.Cycle.Offer.Start ?? DateTimeOffset.MaxValue)
                .ThenBy(r => r.Title).ToList();
            grid.ItemsSource = ordered;
            grid.SelectedItem = ordered.FirstOrDefault(r => r.Cycle.Id == selected);
            SelectionChanged();
        }

        private static string Target(Destination destination)
        {
            switch (destination)
            {
                case Destination.AmazonGames: return "Amazon Games";
                case Destination.Epic: return "Epic Games Store";
                case Destination.Gog: return "GOG";
                case Destination.Microsoft: return "Microsoft Store";
                case Destination.Legacy: return "Legacy Games";
                default: return T("Por identificar en Luna", "Check destination on Luna");
            }
        }

        private void SelectionChanged()
        {
            var cycle = (grid.SelectedItem as Row)?.Cycle;
            var amazon = cycle?.Store == PlayniteFreeGameClaimer.Store.Prime;
            var hasCode = amazon && !string.IsNullOrEmpty(cycle.EncryptedCode);
            confirm.IsEnabled = !busy && cycle != null && Ledger.Active(cycle, DateTimeOffset.UtcNow) && !hasCode;
            saveCode.IsEnabled = !busy && amazon && !cycle.CodeRedeemed &&
                (PrimeFeed.UsesCode(cycle.Offer.Destination) || cycle.Offer.Destination == Destination.Unknown);
            copyCode.IsEnabled = !busy && hasCode;
            confirmCode.IsEnabled = !busy && hasCode;
            redeem.IsEnabled = !busy && amazon;
            linkTarget.IsEnabled = !busy && amazon && cycle.Offer.Destination != Destination.AmazonGames;
        }

        private async System.Threading.Tasks.Task EnterTarget()
        {
            if (!(grid.SelectedItem is Row row)) return;
            var panel = new StackPanel { Margin = new Thickness(16), MinWidth = 390 };
            var input = new TextBox { Margin = new Thickness(0, 4, 0, 8) };
            panel.Children.Add(new Label { Content = T("URL de la ficha oficial del juego", "Official product page URL"), Target = input });
            panel.Children.Add(input);
            var dialog = new Window
            {
                Title = T("Vincular ficha de destino", "Link destination product"),
                Content = panel, SizeToContent = SizeToContent.WidthAndHeight,
                Owner = Window.GetWindow(this), WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            Button(panel, T("Comprobar", "Check"), () =>
            {
                if (!string.IsNullOrWhiteSpace(input.Text)) dialog.DialogResult = true;
            }).IsDefault = true;
            input.Focus();
            if (dialog.ShowDialog() == true) await plugin.LinkPrimeTarget(row.Cycle, input.Text.Trim());
        }

        private void EnterCode()
        {
            if (!(grid.SelectedItem is Row row)) return;
            var panel = new StackPanel { Margin = new Thickness(16), MinWidth = 300 };
            panel.Children.Add(new Label { Content = T("Código de canje", "Redemption code") });
            var input = new PasswordBox { MaxLength = 120, Margin = new Thickness(0, 4, 0, 8) };
            panel.Children.Add(input);
            var dialog = new Window
            {
                Title = T("Guardar código", "Save code"), Content = panel, SizeToContent = SizeToContent.WidthAndHeight,
                Owner = Window.GetWindow(this), WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            Button(panel, T("Guardar", "Save"), () =>
            {
                if (!string.IsNullOrWhiteSpace(input.Password)) dialog.DialogResult = true;
            }).IsDefault = true;
            input.Focus();
            if (dialog.ShowDialog() == true) plugin.SaveCode(row.Cycle, input.Password);
            input.Clear();
        }

        private void Column(string label, string property, bool star = false) => grid.Columns.Add(new DataGridTextColumn
        {
            Header = label, Binding = new Binding(property), Width = star ? new DataGridLength(1, DataGridLengthUnitType.Star) : DataGridLength.Auto
        });

        private static Button Button(Panel panel, string label, Action click)
        {
            var button = new Button { Content = label, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 3, 8, 3) };
            button.Click += (_, __) => click();
            panel.Children.Add(button);
            return button;
        }
    }
}

