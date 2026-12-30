using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace ToolkitLauncher
{
    public partial class MainWindow
    {
        private SessionSettings sessionSettings = new();
        private Guid? activeSessionProfile;
        private bool restoringSession = true;
        private bool sessionInitialized;
        private DispatcherTimer sessionSaveTimer;
        private DispatcherOperation pendingSessionRestore;
        private FrameworkElement[] sessionControls;
        private FrameworkElement[] lightmapDraftControls;
        private RadioButton[][] sessionRadioGroups;
        private readonly Dictionary<string, JsonElement> sessionDefaults = new();

        private Guid? SelectedSessionProfile =>
            (toolkit_selection.SelectedItem as ComboBoxItem)?.Tag is Guid id ? id : null;

        private void InitializeSession()
        {
            sessionSettings = SessionSettings.Load();
            // Explicitly register inputs, including those on tabs not currently displayed.
            sessionControls = new FrameworkElement[]
            {
                compile_level_path, light_quality_slider, light_quality_level, lightmap_group, lightmapper_globals_path,
                instance_value, phantom_hack, disable_asserts, struct_auto_fbx, output_mode,
                structure_import_type, import_check, import_force, import_repro, import_draft,
                import_seam_debug, import_skip_instances, import_local, import_farm_seams, import_farm_bsp,
                import_decompose_instances, import_suppress_errors_to_vrml, bsp_path, compile_text_path, string_encoding,
                compile_image_path, bitmap_compile_type, bitmap_compression_type, debug_plate, bitmap_clear_old_settings,
                compile_model_path, character_fp_path, weapon_fp_path, phantom_hack_collision, h2_lod_logic,
                accurate_render, prt_enabled, sky_model, pda_model, model_auto_fbx,
                model_generate_shaders, fp_anim, verbose_anim, uncompressed_anim, reset_compression,
                import_sound_path, import_ltf_path, platform_type, bitrate_slider, class_dropdown,
                sound_import_type, sound_compression_type, bank_extension, package_level_path, log_tag_loads,
                cache_type, resource_map_usage, cache_compress, cache_resource_sharing, cache_multilingual_sounds,
                cache_remastered_support, cache_mp_tag_sharing, xml_path, asset_type, createDirectories,
                show_output, json_rebuild, biped, crate, creature,
                device_control, device_machine, device_terminal, effect_scenery, equipment,
                giant, scenery, vehicle, weapon, keep_extract_list,
                extract_bitmaps_tga, halo2_move_directory, fix_sound_path, bank_extension_repair, custom_command_text,
                task_tabs,
            };
            sessionRadioGroups = new[]
            {
                new[] { Draft, Final },
                new[] { CompileOnly, LightOnly, CompileAndLight },
                new[] { model_compile_render, model_compile_collision, model_compile_physics,
                    model_compile_animations, model_compile_all },
                new[] { generate_sidecar, fbx_to_gr2, import_sidecar, import_all },
            };
            lightmapDraftControls = new FrameworkElement[]
            {
                lightmap_is_checkboard, lightmap_is_direct_only, lightmap_is_draft,
                lightmap_sample_count, lightmap_photon_count, lightmap_AA_sample_count,
                lightmap_gather_dist,
            };

            foreach (var control in sessionControls)
            {
                var value = ReadSessionValue(control);
                // Profile-dependent dropdowns are populated later; their default is the first item.
                if (value.ValueKind != JsonValueKind.Null &&
                    control != light_quality_level && control != class_dropdown)
                    sessionDefaults[control.Name] = value;
                WatchSessionControl(control);
            }
            foreach (var group in sessionRadioGroups)
            {
                sessionDefaults[group[0].Name] = JsonSerializer.SerializeToElement(
                    group.FirstOrDefault(button => button.IsChecked == true)?.Name ?? group[0].Name);
                foreach (var button in group)
                    button.Checked += (_, _) => RecordRadioGroup(group);
            }
            foreach (var control in lightmapDraftControls)
                WatchSessionControl(control, lightmapDraft: true);

            ((INotifyCollectionChanged)extract_tag_list.Items).CollectionChanged += (_, _) => RecordSessionLists();
            ((INotifyCollectionChanged)recent_cmds.Items).CollectionChanged += (_, _) => RecordSessionLists();

            sessionSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
            sessionSaveTimer.Tick += (_, _) => SaveSession();
            sessionInitialized = true;
        }

        private void WatchSessionControl(FrameworkElement control, bool lightmapDraft = false)
        {
            void Changed() => RecordSessionControl(control, lightmapDraft);
            switch (control)
            {
                case TextBox text:
                    text.TextChanged += (_, _) => Changed();
                    break;
                case ToggleButton toggle:
                    toggle.Checked += (_, _) => Changed();
                    toggle.Unchecked += (_, _) => Changed();
                    toggle.Indeterminate += (_, _) => Changed();
                    break;
                case Slider slider:
                    slider.ValueChanged += (_, _) => Changed();
                    break;
                case Selector selector:
                    selector.SelectionChanged += (sender, args) =>
                    {
                        if (args.OriginalSource == sender)
                            Changed();
                    };
                    break;
            }
        }

        private static string ItemKey(object item) => item switch
        {
            TabItem tab => tab.Header?.ToString(),
            ComboBoxItem combo => combo.Content?.ToString(),
            _ => item?.ToString(),
        };

        private static JsonElement ReadSessionValue(FrameworkElement control) => control switch
        {
            TextBox text => JsonSerializer.SerializeToElement(text.Text),
            ToggleButton toggle => JsonSerializer.SerializeToElement(toggle.IsChecked),
            Slider slider => JsonSerializer.SerializeToElement(slider.Value),
            Selector selector => JsonSerializer.SerializeToElement(ItemKey(selector.SelectedItem)),
            _ => JsonSerializer.SerializeToElement<object>(null),
        };

        private static bool ApplySessionValue(FrameworkElement control, JsonElement value)
        {
            switch (control)
            {
                case TextBox text when value.ValueKind == JsonValueKind.String:
                    text.Text = value.GetString();
                    return true;
                case ToggleButton toggle when value.ValueKind == JsonValueKind.True || value.ValueKind == JsonValueKind.False:
                    toggle.IsChecked = value.GetBoolean();
                    return true;
                case Slider slider when value.ValueKind == JsonValueKind.Number &&
                    value.TryGetDouble(out double number) && double.IsFinite(number) &&
                    number >= slider.Minimum && number <= slider.Maximum:
                    slider.Value = number;
                    return true;
                case Selector selector when value.ValueKind == JsonValueKind.String:
                    foreach (object item in selector.Items)
                    {
                        if (ItemKey(item) != value.GetString())
                            continue;
                        if (item is TabItem tab && (tab.Visibility != Visibility.Visible || !tab.IsEnabled))
                            continue;
                        selector.SelectedItem = item;
                        return true;
                    }
                    break;
            }
            return false;
        }

        private SessionSettings.ProfileSession CurrentSession()
        {
            if (!sessionInitialized || restoringSession || activeSessionProfile is not Guid id ||
                SelectedSessionProfile != id)
                return null;
            return sessionSettings.Profiles[id];
        }

        private void RecordSessionControl(FrameworkElement control, bool lightmapDraft)
        {
            var state = CurrentSession();
            if (state == null || (lightmapDraft && lightmap_config_ui.Visibility != Visibility.Visible))
                return;
            var value = ReadSessionValue(control);
            // A temporary deselection during a toolkit change must not replace a valid selection.
            if (value.ValueKind == JsonValueKind.Null)
                return;
            (lightmapDraft ? state.LightmapDraft : state.Inputs)[control.Name] = value;
            ScheduleSessionSave();
        }

        private void RecordRadioGroup(RadioButton[] group)
        {
            var state = CurrentSession();
            var selected = group.FirstOrDefault(button => button.IsChecked == true);
            if (state == null || selected == null)
                return;
            state.Inputs[group[0].Name] = JsonSerializer.SerializeToElement(selected.Name);
            ScheduleSessionSave();
        }

        private void RecordSessionLists()
        {
            var state = CurrentSession();
            if (state == null)
                return;
            state.ExtractTags = extract_tag_list.Items.OfType<string>().ToList();
            state.RecentCommands = recent_cmds.Items.Cast<object>().Select(ItemKey)
                .Where(value => !string.IsNullOrEmpty(value)).ToList();
            recent_cmds.IsEnabled = recent_cmds.Items.Count > 0;
            ScheduleSessionSave();
        }

        private void ScheduleSessionSave()
        {
            sessionSaveTimer.Stop();
            sessionSaveTimer.Start();
        }

        private void SaveSession()
        {
            sessionSaveTimer?.Stop();
            if (sessionInitialized)
                sessionSettings.Save();
        }

        private void QueueSessionRestore()
        {
            if (!sessionInitialized)
                return;
            restoringSession = true;
            pendingSessionRestore?.Abort();
            // Let profile bindings rebuild their ItemsSource and visibility before restoring.
            pendingSessionRestore = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(RestoreSession));
        }

        private void RestoreSession()
        {
            pendingSessionRestore = null;
            Guid? id = SelectedSessionProfile;
            sessionSettings.Profiles.TryGetValue(id ?? Guid.Empty, out var saved);
            var state = new SessionSettings.ProfileSession();
            restoringSession = true;
            try
            {
                Custom_Command.Visibility = Visibility.Collapsed;
                lightmap_config_ui.Visibility = Visibility.Collapsed;
                lightmapConfig = null;
                // These ItemsSources are toolkit-dependent and must reflect the new profile.
                light_quality_level.GetBindingExpression(ItemsControl.ItemsSourceProperty)?.UpdateTarget();
                class_dropdown.GetBindingExpression(ItemsControl.ItemsSourceProperty)?.UpdateTarget();

                foreach (var control in sessionControls)
                {
                    if (saved?.Inputs != null && saved.Inputs.TryGetValue(control.Name, out var value) &&
                        ApplySessionValue(control, value))
                        continue;
                    if (sessionDefaults.TryGetValue(control.Name, out value) && ApplySessionValue(control, value))
                        continue;
                    if (control is Selector selector)
                        selector.SelectedIndex = selector.Items.Count > 0 ? 0 : -1;
                }
                foreach (var group in sessionRadioGroups)
                {
                    string name = sessionDefaults[group[0].Name].GetString();
                    if (saved?.Inputs != null && saved.Inputs.TryGetValue(group[0].Name, out var value) &&
                        value.ValueKind == JsonValueKind.String &&
                        group.Any(button => button.Name == value.GetString()))
                        name = value.GetString();
                    group.First(button => button.Name == name).IsChecked = true;
                }

                extract_tag_list.Items.Clear();
                foreach (string tag in saved?.ExtractTags ?? new List<string>())
                    if (!string.IsNullOrEmpty(tag))
                        extract_tag_list.Items.Add(tag);
                recent_cmds.Items.Clear();
                foreach (string command in saved?.RecentCommands ?? new List<string>())
                    if (!string.IsNullOrEmpty(command))
                        recent_cmds.Items.Add(new ComboBoxItem { Content = command });
                recent_cmds.IsEnabled = recent_cmds.Items.Count > 0;
                recent_cmds.SelectedIndex = -1;

                UpdateSidecarOptions();
                if (id.HasValue)
                    UpdateSidecarPath();

                foreach (var control in sessionControls)
                {
                    var value = ReadSessionValue(control);
                    if (value.ValueKind != JsonValueKind.Null)
                        state.Inputs[control.Name] = value;
                }
                foreach (var group in sessionRadioGroups)
                    state.Inputs[group[0].Name] = JsonSerializer.SerializeToElement(
                        group.FirstOrDefault(button => button.IsChecked == true)?.Name ?? group[0].Name);
                state.ExtractTags = extract_tag_list.Items.OfType<string>().ToList();
                state.RecentCommands = recent_cmds.Items.Cast<object>().Select(ItemKey).ToList();
                state.LightmapDraft = saved?.LightmapDraft ?? new();
                if (id is Guid profileId)
                {
                    sessionSettings.Profiles[profileId] = state;
                    sessionSettings.SelectedProfileId = profileId;
                }
                activeSessionProfile = id;
            }
            finally
            {
                restoringSession = false;
            }
            ScheduleSessionSave();
        }

        private void RestoreLightmapDraft()
        {
            var state = CurrentSession();
            if (state == null)
                return;
            restoringSession = true;
            try
            {
                foreach (var control in lightmapDraftControls)
                    if (state.LightmapDraft.TryGetValue(control.Name, out var value))
                        ApplySessionValue(control, value);
            }
            finally { restoringSession = false; }
        }
    }
}
