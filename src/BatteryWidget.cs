using System;
using System.Collections.Generic;
using System.Drawing;

namespace FusionDesk
{
    /// <summary>
    /// The island's card with the charges of the devices that report them to Windows: the laptop's battery first, then the
    /// Bluetooth and HID devices. A device that keeps its charge in its own app (a wireless headset with a USB dongle, for
    /// example) is not listed.
    /// </summary>
    class BatteryWidget : Widget
    {
        /// <summary>The most devices the card shows: the card keeps a height that fits under the island.</summary>
        public const int MaxRows = 4;

        readonly DeviceBatteries devices = new DeviceBatteries();
        List<DeviceCharge> rows = new List<DeviceCharge>();

        public BatteryWidget(Settings s) : base("charges", "Device charges", s) { }

        protected override bool DefaultEnabled { get { return false; } }

        /// <summary>The devices are read only while the island shows the card (see Island).</summary>
        public void SetReading(bool on)
        {
            devices.SetActive(on);
        }

        /// <summary>The laptop's battery (read from the power status, so it needs no wait), then the other devices.</summary>
        protected override void Prepare()
        {
            var list = new List<DeviceCharge>();
            bool charging;
            int laptop = SysMonitor.Battery(out charging);
            if (laptop >= 0) list.Add(new DeviceCharge { Name = "This PC", Percent = laptop, Charging = charging });
            foreach (var d in devices.Snapshot)
                if (!d.Laptop) list.Add(d);
            if (list.Count > MaxRows) list.RemoveRange(MaxRows, list.Count - MaxRows);
            rows = list;
        }

        public override int ContentHeight
        {
            get { return Gfx.S(44 + 44 * Math.Max(1, rows.Count)); }
        }

        protected override void Draw(Graphics g, float width)
        {
            Header(g, "Device charges");
            float x = Gfx.Sf(18), w = width - Gfx.Sf(36), y = Gfx.Sf(34);
            if (rows.Count == 0)
            {
                Gfx.TextIn(g, devices.Ready ? "No device reports its charge." : "Reading devices…",
                    Gfx.F(13, FontStyle.Regular), Fg, new RectangleF(x, y, w, Gfx.Sf(20)), StringAlignment.Near, StringAlignment.Near);
                if (devices.Ready)
                    Gfx.TextIn(g, "Only what Windows reports appears here.", Gfx.F(11, FontStyle.Regular), Dim,
                        new RectangleF(x, y + Gfx.Sf(20), w, Gfx.Sf(18)), StringAlignment.Near, StringAlignment.Near);
                return;
            }
            foreach (var d in rows)
            {
                Gfx.TextIn(g, d.Name, Gfx.F(13, FontStyle.Regular), Fg, new RectangleF(x, y, w - Gfx.Sf(100), Gfx.Sf(20)),
                    StringAlignment.Near, StringAlignment.Near);
                Gfx.TextIn(g, d.Percent + " %" + (d.Charging ? "  charging" : ""), Gfx.F(12, FontStyle.Regular), Dim,
                    new RectangleF(x, y, w, Gfx.Sf(20)), StringAlignment.Far, StringAlignment.Near);
                bool low = d.Percent <= 20 && !d.Charging;
                Gfx.Bar(g, new RectangleF(x, y + Gfx.Sf(22), w, Gfx.Sf(6)), d.Percent / 100f,
                    low ? Color.FromArgb(255, 255, 90, 90) : Accent);
                y += Gfx.Sf(44);
            }
        }
    }
}
