// Rage Bridge V - "liquid glass" HUD drawn only with game natives (DRAW_RECT + text), so it layers correctly with
// the game's own HUD and costs a few dozen draw calls. Glass is chrome only (panels, pills); content stays plain text.
// Tokens: base #0F172A at 74% (84% without blur, 94% opaque mode), rim white 35%, text #F8FAFC / muted #94A3B8,
// accent police blue #5AC8FA, danger #EF4444, incoming amber #F59E0B. Body text keeps >= 4.5:1 over a white scene.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using GTA.Native;
using LSPD_First_Response.Mod.Callouts;
using Rage;

namespace RageBridge
{
    public static class Ui
    {
        public static readonly Color Accent = Color.FromArgb(90, 200, 250), Danger = Color.FromArgb(239, 68, 68),
            Amber = Color.FromArgb(245, 158, 11), Good = Color.FromArgb(34, 197, 94), Text = Color.FromArgb(248, 250, 252),
            Muted = Color.FromArgb(148, 163, 184), Base = Color.FromArgb(15, 23, 42), Body = Color.FromArgb(226, 232, 240);
        public static bool Opaque, Blur = true;

        // ---------- primitives (virtual 1920x1080 pixels) ----------
        static float X(float px) { return px / 1920f; }
        static float Y(float px) { return px / 1080f; }

        public static void Rect(float x, float y, float w, float h, Color c, int a)
        {
            if (w <= 0 || h <= 0 || a <= 0) return;
            Nat.Run(Hash.DRAW_RECT, X(x + w / 2f), Y(y + h / 2f), X(w), Y(h), (int)c.R, (int)c.G, (int)c.B, Math.Min(255, a), false);
        }

        // Rounded rectangle from non-overlapping slices (uniform alpha, no texture needed).
        public static void Round(float x, float y, float w, float h, float r, Color c, int a)
        {
            r = Math.Min(r, Math.Min(w, h) / 2f);
            if (r < 1.5f) { Rect(x, y, w, h, c, a); return; }
            const int steps = 3;
            float bh = r / steps;
            Rect(x, y + r, w, h - 2 * r, c, a);
            for (int i = 0; i < steps; i++)
            {
                float dy = r - (i + 0.5f) * bh;
                float inset = r - (float)Math.Sqrt(Math.Max(0, r * r - dy * dy));
                Rect(x + inset, y + i * bh, w - 2 * inset, bh, c, a);
                Rect(x + inset, y + h - (i + 1) * bh, w - 2 * inset, bh, c, a);
            }
        }

        public static void Glass(float x, float y, float w, float h, float r, Color tint, float fade)
        {
            int baseA = (int)((Opaque ? 240 : Blur ? 190 : 214) * fade);
            Round(x, y, w, h, r, Base, baseA);
            if (tint != Color.Empty) Round(x, y, w, h, r, tint, (int)(20 * fade));
            Rect(x + r, y + 1, w - 2 * r, Math.Max(2, h * 0.38f), Color.White, (int)(10 * fade)); // sheen
            Rect(x + r, y, w - 2 * r, 1.2f, Color.White, (int)(92 * fade));                      // specular rim
            Rect(x + r, y + h - 1.2f, w - 2 * r, 1.2f, Color.Black, (int)(70 * fade));
            Rect(x, y + r, 1.2f, h - 2 * r, Color.White, (int)(34 * fade));
            Rect(x + w - 1.2f, y + r, 1.2f, h - 2 * r, Color.White, (int)(22 * fade));
        }

        // align: 0 left, 1 center, 2 right (for right, x is the right edge)
        public static void Txt(string s, float x, float y, float scale, Color c, int a, int font, int align, float wrap)
        {
            if (string.IsNullOrEmpty(s) || a <= 0) return;
            Nat.Run(Hash.SET_TEXT_FONT, font);
            Nat.Run(Hash.SET_TEXT_SCALE, scale, scale);
            Nat.Run(Hash.SET_TEXT_COLOUR, (int)c.R, (int)c.G, (int)c.B, Math.Min(255, a));
            Nat.Run(Hash.SET_TEXT_DROPSHADOW, 1, 0, 0, 0, Math.Min(200, a));
            if (align == 1) Nat.Run(Hash.SET_TEXT_CENTRE, true);
            else if (align == 2) { Nat.Run(Hash.SET_TEXT_RIGHT_JUSTIFY, true); Nat.Run(Hash.SET_TEXT_WRAP, 0f, X(x)); }
            else if (wrap > 0) Nat.Run(Hash.SET_TEXT_WRAP, X(x), X(x + wrap));
            Nat.Run(Hash.BEGIN_TEXT_COMMAND_DISPLAY_TEXT, "STRING");
            Nat.TextComponent(s);
            Nat.Run(Hash.END_TEXT_COMMAND_DISPLAY_TEXT, align == 2 ? 0f : X(x), Y(y), 0);
        }

        static void Hint(string s, float x, float y, float w) { Txt(s, x, y, 0.26f, Muted, 255, 0, 0, w); }
        static void Beep(string s) { Nat.Run(Hash.PLAY_SOUND_FRONTEND, -1, s, "HUD_FRONTEND_DEFAULT_SOUNDSET", true); }

        internal static void BlockGameInput()
        {
            foreach (int c in new[] { 27, 172, 173, 174, 175, 176, 177, 199, 200, 24, 25, 37, 85, 81, 82, 19, 140, 141, 142, 143, 257, 263, 264, 51, 52 })
                Nat.Run(Hash.DISABLE_CONTROL_ACTION, 0, c, true);
        }

        // ---------- menu ----------
        public sealed class Item
        {
            public string Label, Detail; public Action Action;
            public Item(string label, string detail, Action action) { Label = label; Detail = detail; Action = action; }
        }
        sealed class Menu { public string Title, Subtitle; public List<Item> Items; public int Index, Top; }
        static readonly Stack<Menu> menus = new Stack<Menu>();
        public static bool MenuOpen { get { return menus.Count > 0; } }
        static int repeatKey; static DateTime repeatAt;

        public static void OpenMenu(string title, string subtitle, List<Item> items)
        {
            if (items == null || items.Count == 0) return;
            menus.Push(new Menu { Title = title, Subtitle = subtitle, Items = items });
            Beep("SELECT");
        }
        public static void CloseMenus() { menus.Clear(); }

        static bool Pressed(Keys k)
        {
            if (Input.JustPressed(k)) { repeatKey = (int)k; repeatAt = DateTime.UtcNow.AddMilliseconds(380); return true; }
            if (repeatKey == (int)k && Input.RawDown((int)k) && DateTime.UtcNow >= repeatAt) { repeatAt = DateTime.UtcNow.AddMilliseconds(85); return true; }
            return false;
        }

        static void MenuInput(Menu m)
        {
            BlockGameInput();
            int n = m.Items.Count;
            if (Pressed(Keys.Down) || Pressed(Keys.NumPad2)) { m.Index = (m.Index + 1) % n; Beep("NAV_UP_DOWN"); }
            if (Pressed(Keys.Up) || Pressed(Keys.NumPad8)) { m.Index = (m.Index - 1 + n) % n; Beep("NAV_UP_DOWN"); }
            if (Input.JustPressed(Keys.Back) || Input.JustPressed(Keys.NumPad0)) { menus.Pop(); Beep("BACK"); return; }
            if (Input.JustPressed(Keys.Enter) || Input.JustPressed(Keys.NumPad5))
            {
                Item it = m.Items[m.Index];
                Beep("SELECT");
                if (it.Action == null) return;
                int depth = menus.Count;
                Action act = it.Action;
                string label = it.Label;
                // Actions may wait on the game (animations, tasks): run them in a fiber, never on the UI tick.
                GameFiber.StartNew(() => { try { act(); } catch (Exception e) { Log.Error("menu " + label, e); } }, "menu action");
                if (menus.Count == depth) menus.Pop();
            }
        }

        const int Visible = 9;
        static void DrawMenu(Menu m)
        {
            float x = 56, y = 170, w = 470, rowH = 44, head = 92;
            int n = m.Items.Count;
            if (m.Index < m.Top) m.Top = m.Index;
            if (m.Index >= m.Top + Visible) m.Top = m.Index - Visible + 1;
            int shown = Math.Min(Visible, n);
            float h = head + shown * rowH + 46;
            Glass(x, y, w, h, 14, Accent, 1f);
            Txt(m.Title.ToUpperInvariant(), x + 24, y + 16, 0.62f, Text, 255, 4, 0, 0);
            Txt(m.Subtitle ?? "", x + 24, y + 54, 0.3f, Muted, 255, 0, 0, w - 48);
            Rect(x + 24, y + head - 6, w - 48, 1, Color.White, 40);
            for (int i = 0; i < shown; i++)
            {
                int idx = m.Top + i;
                Item it = m.Items[idx];
                float ry = y + head + i * rowH;
                bool sel = idx == m.Index;
                if (sel)
                {
                    Round(x + 12, ry + 3, w - 24, rowH - 6, 10, Color.White, 34);
                    Round(x + 12, ry + 9, 4, rowH - 18, 2, Accent, 255);
                }
                Txt(it.Label, x + 30, ry + 7, 0.34f, sel ? Text : Body, 255, 0, 0, w - 60);
                if (!string.IsNullOrEmpty(it.Detail)) Txt(it.Detail, x + 30, ry + 26, 0.24f, Muted, sel ? 255 : 190, 0, 0, w - 60);
            }
            if (n > Visible) Txt((m.Index + 1) + " / " + n, x + w - 24, y + 26, 0.28f, Muted, 255, 0, 2, 0);
            Hint("Arrows: navigate    Enter: confirm    Backspace: close", x + 24, y + h - 34, w - 48);
        }

        // ---------- cards (ID, vehicle record, frisk) ----------
        sealed class Card { public string Title, Sub; public List<string> Lines; public Color Tint; public DateTime Until; }
        static Card card;
        public static void ShowCard(string title, string sub, List<string> lines, Color tint)
        {
            card = new Card { Title = title, Sub = sub, Lines = lines, Tint = tint, Until = DateTime.UtcNow.AddSeconds(9) };
            Beep("INFO");
        }
        static void DrawCard()
        {
            Card c = card;
            if (c == null) return;
            double left = (c.Until - DateTime.UtcNow).TotalMilliseconds;
            if (left <= 0) { card = null; return; }
            float fade = (float)Math.Min(1.0, left / 400.0);
            float w = 470, x = 1920 - 56 - w, y = 128, h = 96 + c.Lines.Count * 30;
            Glass(x, y, w, h, 14, c.Tint, fade);
            Round(x + 14, y + 18, 5, h - 36, 2, c.Tint, (int)(255 * fade));
            Txt(c.Title, x + 34, y + 14, 0.5f, Text, (int)(255 * fade), 4, 0, w - 60);
            Txt(c.Sub, x + 34, y + 48, 0.28f, Muted, (int)(255 * fade), 0, 0, w - 60);
            for (int i = 0; i < c.Lines.Count; i++) Txt(c.Lines[i], x + 34, y + 82 + i * 30, 0.32f, Text, (int)(255 * fade), 0, 0, w - 60);
        }

        // ---------- callout prompt ----------
        static Callout prompt; static CalloutEngine.Entry promptEntry; static string promptWhere;
        public static void ShowCalloutPrompt(Callout c, CalloutEngine.Entry e)
        {
            Vector3 p = c.CalloutPosition;
            string street = World.GetStreetName(p);
            promptWhere = (string.IsNullOrEmpty(street) ? "" : street + ", ") + Zones.At(p).RealAreaName;
            promptEntry = e; prompt = c;
            Nat.Run(Hash.PLAY_SOUND_FRONTEND, -1, "Text_Arrive_Tone", "Phone_SoundSet_Default", true);
        }
        public static void HideCalloutPrompt() { prompt = null; }
        static void DrawPrompt()
        {
            Callout c = prompt;
            CalloutEngine.Entry e = promptEntry;
            if (c == null || e == null) return;
            float w = 640, x = (1920 - w) / 2f, y = 40, h = 168;
            Glass(x, y, w, h, 16, Amber, 1f);
            Txt("INCOMING CALL", x + 26, y + 16, 0.3f, Amber, 255, 4, 0, 0);
            Txt(e.Plugin ?? "", x + w - 26, y + 18, 0.26f, Muted, 255, 0, 2, 0);
            Txt(string.IsNullOrEmpty(c.CalloutMessage) ? e.Name : c.CalloutMessage, x + 26, y + 42, 0.52f, Text, 255, 4, 0, w - 52);
            float dist = Entities.Player.Position.DistanceTo(c.CalloutPosition);
            Txt(promptWhere + "  -  " + (dist >= 1000 ? (dist / 1000f).ToString("0.0") + " km" : ((int)dist) + " m"), x + 26, y + 84, 0.3f, Body, 255, 0, 0, w - 52);
            if (!string.IsNullOrEmpty(c.CalloutAdvisory)) Txt(c.CalloutAdvisory, x + 26, y + 108, 0.27f, Muted, 255, 0, 0, w - 52);
            double total = Math.Max(1, Config.AcceptSeconds), left = Math.Max(0, (CalloutEngine.PromptUntil - DateTime.UtcNow).TotalSeconds);
            Round(x + 26, y + h - 22, w - 52, 5, 2, Color.White, 40);
            Round(x + 26, y + h - 22, (float)((w - 52) * left / total), 5, 2, Amber, 255);
            Txt(Config.AcceptKey + " : accept", x + w - 26, y + 128, 0.3f, Text, 255, 4, 2, 0);
        }

        // ---------- duty status pill ----------
        static void DrawPill()
        {
            if (!PoliceState.OnDuty) return;
            string state;
            Color dot = Good;
            Pursuit pu = PursuitEngine.Active;
            if (pu != null) { state = "Pursuit - " + pu.Suspects.Count + " suspect(s)"; dot = Danger; }
            else if (PulloverEngine.Current != null) { state = "Traffic stop"; dot = Amber; }
            else if (CalloutEngine.CurrentEntry != null) { state = "Call: " + CalloutEngine.CurrentEntry.Name; dot = Amber; }
            else if (!PoliceState.AvailableForCalls) { state = "Indisponible"; dot = Muted; }
            else { int s = CalloutEngine.SecondsToNext; state = s < 0 ? "Disponible" : "Available - next call ~" + (s / 60) + ":" + (s % 60).ToString("00"); }
            float w = Math.Min(560, 150 + state.Length * 8.6f), h = 36, x = 1920 - 56 - w, y = 64;
            Glass(x, y, w, h, 18, dot, 1f);
            Round(x + 16, y + 13, 10, 10, 5, dot, 255);
            Txt("ON DUTY", x + 36, y + 6, 0.3f, Text, 255, 4, 0, 0);
            Txt(state, x + 126, y + 8, 0.28f, Body, 255, 0, 0, w - 140);
        }

        // ---------- frame ----------
        public static void Draw()
        {
            try
            {
                DrawPill();
                DrawPrompt();
                DrawCard();
                if (Mdt.IsOpen) Mdt.Draw();
                else if (menus.Count > 0) { MenuInput(menus.Peek()); if (menus.Count > 0) DrawMenu(menus.Peek()); }
            }
            catch (Exception e) { Log.Error("ui", e); menus.Clear(); }
        }
    }

    // Police computer: glass window over a blurred scene, tabs Personnes / Vehicules / Appels / Journal / Systeme.
    public static class Mdt
    {
        static bool open;
        static int tab, sel, top;
        static readonly string[] tabs = { "People", "Vehicles", "Calls", "Log", "System" };
        public static Ped LastPed;
        public static Vehicle LastVehicle;
        public static bool IsOpen { get { return open; } }

        static int toggledFrame = -1;
        public static void Toggle()
        {
            open = !open;
            sel = 0; top = 0;
            toggledFrame = Input.Frame; // the key that opened it is still "just pressed" when Draw runs this frame
            if (Ui.Blur) Nat.Run(open ? Hash.TRIGGER_SCREENBLUR_FADE_IN : Hash.TRIGGER_SCREENBLUR_FADE_OUT, 250f);
            Nat.Run(Hash.PLAY_SOUND_FRONTEND, -1, open ? "SELECT" : "BACK", "HUD_FRONTEND_DEFAULT_SOUNDSET", true);
            if (open) Ui.CloseMenus();
        }

        static string VehicleName(Vehicle v)
        {
            return Nat.Call<string>(Hash.GET_FILENAME_FOR_AUDIO_CONVERSATION, Nat.Call<string>(Hash.GET_DISPLAY_NAME_FROM_VEHICLE_MODEL, v.Model.Hash));
        }

        static List<string> Rows(out Action<int> onEnter)
        {
            onEnter = null;
            var r = new List<string>();
            switch (tab)
            {
                case 0:
                    {
                        onEnter = i => { Ped t = Interaction.FindTarget(); if (t != null) LastPed = t; };
                        Ped p = LastPed != null && LastPed.IsValid() ? LastPed : null;
                        if (p == null) { r.Add("No person targeted. Stand in front of someone, then press Enter."); break; }
                        var per = PoliceState.PersonaOf(p);
                        r.Add(per.FullName + "   (" + (per.Gender == LSPD_First_Response.Gender.Male ? "H" : "F") + ", " + per.Age + " years old, born " + per.Birthday.ToString("dd/MM/yyyy") + ")");
                        r.Add("License: " + per.ELicenseState + "     Stops: " + per.TimesStopped + "     Fines: " + per.Citations);
                        r.Add(per.Wanted ? "~r~ACTIVE WARRANT~s~: " + per.AdvisoryText : "~g~No warrant~s~");
                        r.Add("Frisk: " + (PoliceState.Has(PoliceState.Frisked, p) ? string.Join(", ", PoliceState.ContrabandOf(p).Select(c => c.Name).ToArray()) : "not done"));
                        r.Add("Status: " + (PoliceState.Has(PoliceState.Arrested, p) ? "in custody" : PoliceState.Has(PoliceState.Stopped, p) ? "interpelle" : "libre"));
                        r.Add("Enter: target the person in front of you");
                        break;
                    }
                case 1:
                    {
                        onEnter = i => { Vehicle n = NearestVehicle(); if (n != null) LastVehicle = n; };
                        Vehicle v = LastVehicle != null && LastVehicle.IsValid() ? LastVehicle : (PulloverEngine.Current != null ? PulloverEngine.Current.Vehicle : null);
                        if (v == null) { r.Add("No vehicle. Enter: run the plate of the nearest vehicle."); break; }
                        var rec = PoliceState.RecordOf(v);
                        r.Add("Plate " + v.LicensePlate + "   -   " + VehicleName(v) + " " + Palette.ColorName(v.PrimaryColor));
                        r.Add("Owner: " + rec.Owner);
                        r.Add("Registration: " + (rec.Registered ? "~g~valide~s~" : "~r~expiree~s~") + "     Insurance: " + (rec.Insured ? "~g~oui~s~" : "~r~non~s~"));
                        r.Add(rec.Stolen ? "~r~REPORTED STOLEN~s~" : rec.Advisory.Length > 0 ? "~y~" + rec.Advisory + "~s~" : "~g~No report~s~");
                        r.Add("Enter: run the nearest vehicle");
                        break;
                    }
                case 2:
                    {
                        var list = CalloutEngine.Registered.OrderBy(e => e.Plugin).ThenBy(e => e.Name).ToList();
                        if (CalloutEngine.CurrentEntry != null) r.Add("~y~In progress:~s~ " + CalloutEngine.CurrentEntry.Name + " (" + CalloutEngine.CurrentEntry.Plugin + ")");
                        if (list.Count == 0) r.Add("No call registered: go on duty so the plugins can register theirs.");
                        int offset = r.Count;
                        foreach (var e in list) r.Add((e.Disabled ? "~c~" : "") + e.Name + "~s~   ~c~" + e.Plugin + (e.Disabled ? " - " + e.Problem : "") + "~s~");
                        onEnter = i =>
                        {
                            int k = i - offset;
                            if (k < 0 || k >= list.Count || list[k].Disabled || !PoliceState.OnDuty) return;
                            Toggle();
                            CalloutEngine.ForceStart(list[k].Name);
                        };
                        break;
                    }
                case 3:
                    r.Add("Arrests: " + PoliceState.Arrests + "   Fines: " + PoliceState.Citations + "   Calls: " + PoliceState.CalloutsDone + "   Pursuits: " + PoliceState.Pursuits);
                    r.AddRange(PoliceState.History);
                    break;
                default:
                    {
                        foreach (var p in PluginManager.All)
                            r.Add(p.Name + "   ~c~" + p.Status + (p.Callouts > 0 ? " - " + p.Callouts + " calls" : "") + (p.Compat != null && p.Compat.BridgeGaps > 0 ? " - " + p.Compat.BridgeGaps + " API gaps" : "") + (p.Crashes > 0 ? " - " + p.Crashes + " errors" : "") + "~s~");
                        r.Add("Fibers: " + Fibers.RunningCount + " active / " + Fibers.HostCount + " threads   Natives : " + NativeBridge.Calls + "   Audio : " + Scanner.FileCount + " WAV");
                        int baseIdx = r.Count;
                        foreach (var m in ConsoleCommands.All) r.Add("Command: " + m.DeclaringType.Name + "." + m.Name + (m.GetParameters().Length > 0 ? " (parameters required)" : ""));
                        onEnter = i =>
                        {
                            int k = i - baseIdx;
                            if (k < 0 || k >= ConsoleCommands.All.Count) return;
                            var m = ConsoleCommands.All[k];
                            if (m.GetParameters().Length > 0) return;
                            GameFiber.StartNew(() => { try { m.Invoke(null, null); } catch (Exception e) { Log.Error("console " + m.Name, e); } }, "console");
                        };
                        break;
                    }
            }
            return r;
        }

        static Vehicle NearestVehicle()
        {
            Ped player = Entities.Player;
            Vehicle mine = player.CurrentVehicle;
            Vehicle best = null; float bd = 25f;
            foreach (GTA.Vehicle gv in GTA.World.GetNearbyVehicles(Nat.V(player.Position), 25f))
            {
                Vehicle v = Entities.Vehicle(gv.Handle);
                if (v == null || (mine != null && v == mine)) continue;
                float d = v.DistanceTo(player); if (d < bd) { bd = d; best = v; }
            }
            return best;
        }

        public static void Draw()
        {
            Ui.BlockGameInput();
            if (toggledFrame != Input.Frame && (Input.JustPressed(Keys.Back) || Input.JustPressed(Config.ComputerKey))) { Toggle(); return; }
            if (Input.JustPressed(Keys.Right)) { tab = (tab + 1) % tabs.Length; sel = 0; top = 0; }
            if (Input.JustPressed(Keys.Left)) { tab = (tab + tabs.Length - 1) % tabs.Length; sel = 0; top = 0; }
            Action<int> enter;
            List<string> rows = Rows(out enter);
            if (Input.JustPressed(Keys.Down)) sel = Math.Min(rows.Count - 1, sel + 1);
            if (Input.JustPressed(Keys.Up)) sel = Math.Max(0, sel - 1);
            if (Input.JustPressed(Keys.Enter) && enter != null) { enter(sel); if (!open) return; rows = Rows(out enter); }

            float w = 1180, h = 660, x = (1920 - w) / 2f, y = (1080 - h) / 2f;
            Ui.Glass(x, y, w, h, 20, Ui.Accent, 1f);
            Ui.Txt("ONBOARD COMPUTER", x + 32, y + 22, 0.56f, Ui.Text, 255, 4, 0, 0);
            Ui.Txt("Rage Bridge V  -  " + World.TimeOfDay.ToString(@"hh\:mm") + "  -  " + Zones.At(Entities.Player.Position).RealAreaName, x + w - 32, y + 30, 0.28f, Ui.Muted, 255, 0, 2, 0);
            float tx = x + 32;
            for (int i = 0; i < tabs.Length; i++)
            {
                float tw = 36 + tabs[i].Length * 11f;
                if (i == tab) Ui.Round(tx, y + 70, tw, 34, 17, Color.White, 40);
                Ui.Txt(tabs[i], tx + tw / 2f, y + 76, 0.32f, i == tab ? Ui.Text : Ui.Muted, 255, 0, 1, 0);
                tx += tw + 10;
            }
            Ui.Rect(x + 32, y + 118, w - 64, 1, Color.White, 40);
            const int vis = 13;
            if (sel >= rows.Count) sel = Math.Max(0, rows.Count - 1);
            if (sel < top) top = sel;
            if (sel >= top + vis) top = sel - vis + 1;
            for (int i = 0; i < Math.Min(vis, rows.Count - top); i++)
            {
                int idx = top + i;
                float ry = y + 134 + i * 36;
                if (idx == sel) { Ui.Round(x + 22, ry - 2, w - 44, 34, 10, Color.White, 28); Ui.Round(x + 22, ry + 6, 4, 18, 2, Ui.Accent, 255); }
                Ui.Txt(rows[idx], x + 40, ry + 4, 0.32f, Ui.Text, 255, 0, 0, w - 80);
            }
            Ui.Txt("Left/Right: tabs    Up/Down: select    Enter: action    " + Config.ComputerKey + " or Backspace: close", x + 32, y + h - 36, 0.26f, Ui.Muted, 255, 0, 0, w - 64);
        }
    }
}
