using System;
using Fika.Core.Networking.LiteNetLib.Utils;

namespace TowerDefence.Coop;

// No client command changes the wave, victory flag, inventory, profile or host state.
// A client requests the current view. The host replies only to the requesting peer.
public struct TDViewRequest : INetSerializable
{
    public int Key, Token;
    public void Serialize(NetDataWriter w) { w.Put(Key); w.Put(Token); }
    public void Deserialize(NetDataReader r) { Key = r.GetInt(); Token = r.GetInt(); }
}

public struct TDView : INetSerializable
{
    public int Key, Token, Seq, Seat, Difficulty, Phase, Wave, Waves, Count, Left, Seconds;
    public void Serialize(NetDataWriter w)
    {
        w.Put(Key); w.Put(Token); w.Put(Seq); w.Put(Seat); w.Put(Difficulty); w.Put(Phase);
        w.Put(Wave); w.Put(Waves); w.Put(Count); w.Put(Left); w.Put(Seconds);
    }
    public void Deserialize(NetDataReader r)
    {
        Key = r.GetInt(); Token = r.GetInt(); Seq = r.GetInt(); Seat = r.GetInt();
        Difficulty = r.GetInt(); Phase = r.GetInt(); Wave = r.GetInt(); Waves = r.GetInt();
        Count = r.GetInt(); Left = r.GetInt(); Seconds = r.GetInt();
    }
}

internal static class Wire
{
    internal static readonly string[] Ids = { "child", "easy", "normal", "hard", "very_hard", "impossible" };
    internal static readonly string[] Titles = { "Детская", "Лёгкая", "Нормальная", "Сложная", "Очень сложная", "Невозможная" };
    internal const int Waiting = -1;
    internal const int Secret = 5;

    // Stable across Mono processes, scoped to this lobby and protocol version.
    internal static int LobbyKey(
    string group,
    string code,
    string zoneId)
    {
        if (string.IsNullOrEmpty(group) ||
            string.IsNullOrEmpty(code) ||
            string.IsNullOrEmpty(zoneId))
            return 0;

        uint h = 2166136261;

        string lobbyData =
            "TD1:bigmap:" + zoneId + ":" + group + ":" + code;

        foreach (char c in lobbyData)
            h = unchecked((h ^ c) * 16777619);

        return h == 0 ? 1 : unchecked((int)h);
    }

    internal static bool Accept(TDView v, int key, int token, int lastSeq)
    {
        if (key == 0 || token == 0 || v.Key != key || v.Token != token || v.Seq <= lastSeq ||
            v.Seat < 1 || v.Seat > 32 || v.Difficulty < 0 || v.Difficulty >= Ids.Length ||
            v.Phase < Waiting || v.Phase > (int)WaveManager.Phase.Exiting ||
            v.Seconds < -1 || v.Seconds > 86400) return false;
        if (v.Difficulty == Secret || v.Phase == Waiting || (v.Phase == (int)WaveManager.Phase.Error && v.Waves == 0))
            return v.Count == 0 && v.Left == 0 && v.Wave == 0 && v.Waves == 0 && v.Seconds == -1;
        return v.Wave > 0 && v.Wave <= v.Waves && v.Waves <= 64 &&
               v.Count > 0 && v.Count <= 64 && v.Left >= 0 && v.Left <= v.Count &&
               (v.Phase != (int)WaveManager.Phase.Victory || (v.Left == 0 && v.Wave == v.Waves));
    }
}
