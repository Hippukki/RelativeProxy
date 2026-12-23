// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

/// <remarks>Проверки протокола используют потоки в памяти.</remarks>
internal partial class Runner
{
    /// <summary>
    /// Проверить обмен настройками, сообщениями и командой остановки.
    /// </summary>
    static void CheckSessionProtocol()
    {
        var originalProfile = Sample();
        var originalPlan = TrafficPlan.Sample();
        using var pipe = new MemoryStream();
        SessionProtocol.WriteSettings(pipe, originalProfile, originalPlan);
        var settings = pipe.ToArray();
        pipe.WriteByte(0x44);
        pipe.Position = 0;
        Check(SessionProtocol.TryReadSettings(pipe, out var profile, out var plan), "Read worker settings");
        Check(profile.Encode().SequenceEqual(originalProfile.Encode()), "Worker receives complete profile");
        Check(plan.Encode().SequenceEqual(originalPlan.Encode()), "Worker receives complete ordered plan");
        Check(SessionProtocol.ReadStop(pipe) == SessionProtocol.Stop, "Stop byte follows both frames");
        Check(SessionProtocol.ReadStop(pipe) != SessionProtocol.Stop, "EOF is not an explicit stop");

        using var truncated = new MemoryStream(settings, 0, settings.Length - 1);
        Check(!SessionProtocol.TryReadSettings(truncated, out _, out _), "Truncated plan");
        using var oversized = new MemoryStream(BitConverter.GetBytes(6001));
        Check(!SessionProtocol.TryReadSettings(oversized, out _, out _), "Oversized profile");
        using var badPlan = new MemoryStream(settings);
        badPlan.Position = 4 + originalProfile.Encode().Length;
        badPlan.Write(BitConverter.GetBytes(TrafficPlan.MaxBytes + 1));
        badPlan.Position = 0;
        Check(!SessionProtocol.TryReadSettings(badPlan, out _, out _), "Oversized plan");

        using var reports = new MemoryStream(Encoding.UTF8.GetBytes("noise\nTRACE|a|b\nSTOPPED|готово\n"));
        var received = new List<string>();
        SessionProtocol.ReadReports(reports, (kind, message) => received.Add(kind + "/" + message));
        Check(received.SequenceEqual(new[] { "TRACE/a|b", "STOPPED/готово" }), "Report framing and UTF-8");
        using var lost = new MemoryStream(Encoding.UTF8.GetBytes("HELD|blocked\n"));
        bool disconnected = false;
        try
        {
            SessionProtocol.ReadReports(lost, (_, _) => { });
        }
        catch (IOException)
        {
            disconnected = true;
        }
        Check(disconnected, "The worker must send a terminal status before closing");
    }
}
