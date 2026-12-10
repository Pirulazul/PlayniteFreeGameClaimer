// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Playnite.SDK;

namespace PlayniteFreeGameClaimer
{
    internal sealed class StoreOptions
    {
        public Mode Mode { get; set; }
        public bool Games { get; set; } = true;
        public bool Dlc { get; set; }
        public bool Upcoming { get; set; }
        public bool Includes(Category category) => category == Category.Game ? Games : Dlc;
    }

    internal sealed class Preferences
    {
        public bool Startup { get; set; } = true;
        public bool Periodic { get; set; } = true;
        public bool SyncSteam { get; set; }
        public bool SyncOtherStores { get; set; }
        public int Hours { get; set; } = 6;
        public string Country { get; set; } = DefaultCountry();
        public Dictionary<Store, StoreOptions> Stores { get; set; } = Defaults();

        private static string DefaultCountry()
        {
            var country = RegionInfo.CurrentRegion.TwoLetterISORegionName;
            return country.Length == 2 ? country : "US";
        }

        private static Dictionary<Store, StoreOptions> Defaults() =>
            Enum.GetValues(typeof(Store)).Cast<Store>().ToDictionary(s => s,
                s => new StoreOptions { Mode = s == Store.Prime || s == Store.IndieGala ? Mode.Disabled : Mode.Manual });
    }

    internal static class Labels
    {
        public static string T(string es, string en) =>
            CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es" ? es : en;

        public static string Shop(Store store)
        {
            switch (store)
            {
                case Store.Epic: return "Epic Games Store";
                case Store.Gog: return "GOG";
                case Store.Prime: return "Prime Gaming";
                default: return store.ToString();
            }
        }
    }

    internal sealed class Settings : ISettings
    {
        private readonly Claimer plugin;
        private SettingsView view;
        public Preferences Current { get; private set; }

        public Settings(Claimer plugin, Preferences current)
        {
            this.plugin = plugin;
            Current = current ?? new Preferences();
            var defaults = new Preferences();
            if (Current.Stores == null) Current.Stores = defaults.Stores;
            foreach (var store in defaults.Stores.Keys)
                if (!Current.Stores.TryGetValue(store, out var value) || value == null)
                    Current.Stores[store] = defaults.Stores[store];
            if (Current.Hours < 1 || Current.Hours > 168) Current.Hours = defaults.Hours;
            if (!ValidCountry(Current.Country)) Current.Country = defaults.Country;
        }

        private static bool ValidCountry(string country) =>
            country?.Length == 2 && country.All(c => c >= 'A' && c <= 'Z');

        public UserControl View()
        {
            view = new SettingsView(Current);
            return view;
        }

        public void BeginEdit() { }
        public void CancelEdit() { view = null; }
        public void EndEdit()
        {
            if (view == null) return;
            var updated = view.Read();
            plugin.Persist(updated);
            Current = updated;
            view = null;
            plugin.SettingsChanged();
        }

        public bool VerifySettings(out List<string> errors)
        {
            errors = new List<string>();
            if (view == null) return true;
            var candidate = view.Read();
            if (candidate.Hours < 1 || candidate.Hours > 168)
                errors.Add(Labels.T("El intervalo debe estar entre 1 y 168 horas.", "Choose an interval from 1 to 168 hours."));
            if (!ValidCountry(candidate.Country))
                errors.Add(Labels.T("Introduce un código de país de dos letras.", "Enter a two-letter country code."));
            return errors.Count == 0;
        }
    }

    internal sealed class SettingsView : UserControl
    {
        private readonly CheckBox startup, periodic, sync, syncOther;
        private readonly TextBox hours, country;
        private readonly Dictionary<Store, StoreFields> stores = new Dictionary<Store, StoreFields>();

        private sealed class StoreFields
        {
            public ComboBox Mode;
            public CheckBox Games, Dlc, Upcoming;
        }

        public SettingsView(Preferences settings)
        {
            var panel = new StackPanel { Margin = new Thickness(12) };
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            startup = Check(panel, Labels.T("Comprobar al iniciar Playnite", "Check when Playnite starts"), settings.Startup);
            periodic = Check(panel, Labels.T("Comprobar periódicamente", "Check periodically"), settings.Periodic);
            hours = Field(panel, Labels.T("Intervalo global (horas)", "Global interval (hours)"), settings.Hours.ToString());
            country = Field(panel, Labels.T("País para Epic y Steam (por ejemplo, ES)", "Country for Epic and Steam (for example, US)"), settings.Country);
            sync = Check(panel, Labels.T("Añadir a la biblioteca local los juegos reclamados automáticamente en Steam",
                "Add automatically claimed Steam games to the local library"), settings.SyncSteam);
            syncOther = Check(panel, Labels.T("Añadir a la biblioteca local los juegos confirmados automáticamente en otras tiendas",
                "Add automatically confirmed games from other stores to the local library"), settings.SyncOtherStores);

            foreach (var entry in settings.Stores.OrderBy(e => e.Key))
            {
                var store = entry.Key;
                var options = entry.Value;
                var heading = new TextBlock { Text = Labels.Shop(store), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) };
                heading.SetResourceReference(StyleProperty, "BaseTextBlockStyle");
                panel.Children.Add(heading);
                var choices = new List<string>
                {
                    Labels.T("Desactivado", "Disabled"),
                    Labels.T("Reclamación manual", "Manual claim")
                };
                if (store == Store.Steam || store == Store.Prime || store == Store.IndieGala || store == Store.Gog)
                    choices.Add(Labels.T("Reclamación automática (experimental)", "Automatic claim (experimental)"));
                var mode = new ComboBox { ItemsSource = choices, SelectedIndex = Math.Min((int)options.Mode, choices.Count - 1) };
                panel.Children.Add(mode);
                stores.Add(store, new StoreFields
                {
                    Mode = mode,
                    Games = Check(panel, Labels.T("Juegos para conservar", "Free-to-keep games"), options.Games),
                    Dlc = Check(panel, Labels.T("Contenido descargable (DLC)", "Downloadable content (DLC)"), options.Dlc, store == Store.Epic || store == Store.Steam),
                    Upcoming = Check(panel, Labels.T("Mostrar próximas promociones", "Show upcoming promotions"), options.Upcoming, store == Store.Epic)
                });
            }
        }

        public Preferences Read()
        {
            var settings = new Preferences
            {
                Startup = startup.IsChecked == true,
                Periodic = periodic.IsChecked == true,
                SyncSteam = sync.IsChecked == true,
                SyncOtherStores = syncOther.IsChecked == true,
                Hours = int.TryParse(hours.Text, out var value) ? value : 0,
                Country = country.Text.Trim().ToUpperInvariant()
            };
            foreach (var entry in stores)
                settings.Stores[entry.Key] = new StoreOptions
                {
                    Mode = (Mode)Math.Max(0, entry.Value.Mode.SelectedIndex),
                    Games = entry.Value.Games.IsChecked == true,
                    Dlc = entry.Value.Dlc.IsChecked == true,
                    Upcoming = entry.Value.Upcoming.IsChecked == true
                };
            return settings;
        }

        private static CheckBox Check(Panel panel, string label, bool value, bool enabled = true)
        {
            var check = new CheckBox { Content = label, IsChecked = value, IsEnabled = enabled, Margin = new Thickness(0, 3, 0, 3) };
            panel.Children.Add(check);
            return check;
        }

        private static TextBox Field(Panel panel, string label, string value)
        {
            var box = new TextBox { Text = value, Width = 70, HorizontalAlignment = HorizontalAlignment.Left };
            panel.Children.Add(new Label { Content = label, Target = box });
            panel.Children.Add(box);
            return box;
        }
    }
}

