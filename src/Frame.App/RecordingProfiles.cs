using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Frame.App;

public partial class MainWindow
{
    sealed record RecordingProfile(string Name, int Fps, int Resolution, int Mbps, bool Cursor, bool Combined,
        bool Stems, int After, string Encoder, bool Limit, int Budget, bool DesktopMono = false, bool MicrophoneMono = false)
    {
        public override string ToString() => Name;
    }
    void ProfileControls(StackPanel parent, ComboBox fps, ComboBox resolution, TextBox bitrate, CheckBox cursor,
        CheckBox combined, CheckBox split, ComboBox after, ComboBox encoder, CheckBox limited, TextBox budget, ComboBox desktopChannels, ComboBox micChannels)
    {
        string path = Path.Combine(data,"recording-profiles.json");
        var panel = new StackPanel();
        var name = Field(""); name.MaxLength = 50; name.ToolTip = "New profile name";
        var list = new ComboBox { Margin = new Thickness(0,6,0,6) };
        panel.Children.Add(name); panel.Children.Add(list);
        var row = new WrapPanel(); panel.Children.Add(row);
        Pair(parent,"Recording profiles",panel,"Save the displayed capture settings by name. Load to review, then Apply. Devices, audio switches, shortcuts and folders stay unchanged.");
        List<RecordingProfile> profiles;
        try
        {
            profiles = File.Exists(path) ? JsonSerializer.Deserialize<List<RecordingProfile>>(File.ReadAllText(path)) ?? throw new InvalidDataException() : [];
            if (profiles.Any(p => p == null || string.IsNullOrWhiteSpace(p.Name) || p.Fps is < 0 or > 2 || p.Resolution is < 0 or > 4 || p.After is < 0 or > 4)) throw new InvalidDataException();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        { panel.IsEnabled = false; name.Text = "Check recording-profiles.json"; return; }
        void Refresh(RecordingProfile? selected)
        {
            list.ItemsSource = profiles.ToArray(); list.SelectedItem = selected ?? profiles.FirstOrDefault();
        }
        void Store(List<RecordingProfile> next, RecordingProfile? selected)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temp,JsonSerializer.Serialize(next)); File.Move(temp,path,true);
                profiles = next; Refresh(selected); name.Clear(); Notify("Recording profiles updated.");
            }
            catch (Exception ex) { Notify(ex.Message); }
            finally { try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { } }
        }
        Refresh(null);
        row.Children.Add(ActionButton("Save profile",() =>
        {
            string title = name.Text.Trim();
            if (title.Length == 0) { Notify("Enter a profile name."); return; }
            if (!int.TryParse(bitrate.Text,out var mbps) || mbps is < 2 or > 200 || !int.TryParse(budget.Text,out var limit) || limit is < 64 or > 32768)
            { Notify("Check bitrate and replay disk limit."); return; }
            var previous = profiles.Find(x => string.Equals(x.Name,title,StringComparison.OrdinalIgnoreCase));
            if (previous != null && !QuietDialog.Confirm(this,"Replace profile?",previous.Name,"Replace")) return;
            var profile = new RecordingProfile(title,fps.SelectedIndex,resolution.SelectedIndex,mbps,cursor.IsChecked == true,combined.IsChecked == true,
                split.IsChecked == true,after.SelectedIndex,encoder.SelectedIndex > 0 ? encoders[encoder.SelectedIndex-1].Id : "auto",limited.IsChecked == true,limit,desktopChannels.SelectedIndex == 1,micChannels.SelectedIndex == 1);
            Store([.. profiles.Where(p => p != previous),profile],profile);
        }));
        row.Children.Add(ActionButton("Load",() =>
        {
            if (list.SelectedItem is not RecordingProfile p) return;
            int index = p.Encoder == "auto" ? 0 : encoders.FindIndex(x => x.Id == p.Encoder)+1;
            if (index == 0 && p.Encoder != "auto") { Notify("This profile's encoder is unavailable."); return; }
            fps.SelectedIndex = p.Fps; resolution.SelectedIndex = p.Resolution; bitrate.Text = p.Mbps.ToString();
            desktopChannels.SelectedIndex = p.DesktopMono ? 1 : 0; micChannels.SelectedIndex = p.MicrophoneMono ? 1 : 0;
            cursor.IsChecked = p.Cursor; combined.IsChecked = p.Combined; split.IsChecked = p.Stems; after.SelectedIndex = p.After;
            encoder.SelectedIndex = index; limited.IsChecked = p.Limit; budget.Text = p.Budget.ToString();
            Notify($"Loaded {p.Name}. Review changes before applying.");
        }));
        row.Children.Add(ActionButton("Delete",() =>
        {
            if (list.SelectedItem is RecordingProfile p && QuietDialog.Confirm(this,"Delete recording profile?",p.Name,"Delete"))
                Store(profiles.Where(x => x != p).ToList(),null);
        }));
    }
}
