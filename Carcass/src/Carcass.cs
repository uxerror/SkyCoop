using System;
using System.Linq;
using System.Text.Json;
using LiteNetLib.Utils;

namespace Carcass
{
    // Slot order is part of protocol v1. Integer quarter-kilograms keep partial meat balances exact.
    public static class Species
    {
        public const int Slots = 5;
        public const int MeatUnitsPerKg = 4;
        public static string Group(string prefab) => prefab switch {
            "WILDLIFE_Doe" or "WILDLIFE_Stag" => "deer",
            "WILDLIFE_Wolf" or "WILDLIFE_Wolf_grey" or "WILDLIFE_Wolf_Fluffy Variant" or
            "WILDLIFE_Wolf_Starving" or "WILDLIFE_Wolf_aurora" or "WILDLIFE_Wolf_grey_aurora" or
            "WILDLIFE_Wolf_aurora_Fluffy Variant" or "WILDLIFE_Wolf_Starving_Aurora" => "wolf",
            "WILDLIFE_Bear" or "WILDLIFE_Bear_aurora" => "bear",
            "WILDLIFE_Moose" => "moose",
            "WILDLIFE_Rabbit" => "rabbit",
            "WILDLIFE_Ptarmigan" => "bird",
            "WILDLIFE_CougarA" or "WILDLIFE_CougarA_Aurora" => "cougar",
            _ => null
        };
        public static int[] Stock(string prefab) => Group(prefab) switch {
            "deer" => new[]{32,1,2,0,0}, "wolf" => new[]{16,1,2,0,0},
            "bear" => new[]{96,1,8,0,0}, "moose" => new[]{112,1,10,0,0},
            "rabbit" => new[]{4,1,1,0,0}, "bird" => new[]{2,0,1,4,0},
            "cougar" => new[]{48,1,2,0,1}, _ => null
        };
        public static bool Fits(int[] part, int[] stock) =>
            part?.Length == Slots && stock?.Length == Slots &&
            Enumerable.Range(0, Slots).All(i => part[i] >= 0 && part[i] <= stock[i]) && part.Any(n => n > 0);
        public static bool NeedsBlade(int[] take) => take[1] > 0 || take[4] > 0;
        public static int Seconds(int[] take) => 2 + take[0] + take[1]*8 + take[2]*3 + take[3]*2 + take[4]*6;
    }

    public sealed class Body
    {
        public string Id { get; set; }
        public string Prefab { get; set; }
        public float[] Pose { get; set; } // xyz, quaternion xyzw
        public int[] Left { get; set; }
        public int Version { get; set; }
        [System.Text.Json.Serialization.JsonIgnore]
        public bool WholeRabbit => Prefab=="WILDLIFE_Rabbit" && Left!=null && Left.SequenceEqual(Species.Stock(Prefab));
        public bool Valid() => Guid.TryParseExact(Id, "D", out _) && Version > 0 && Version < int.MaxValue - 2 &&
            Species.Fits(Left, Species.Stock(Prefab)) && Pose?.Length == 7 && Pose.All(float.IsFinite) &&
            Pose.Skip(3).Sum(v=>v*v) is > 0.99f and < 1.01f;
    }

    public sealed class Message
    {
        // Direction-specific IDs avoid entering stock request handlers.
        public const int Request = 0x43520101, Response = 0x43520102;
        public string Op { get; set; }
        public string Scene { get; set; }
        public string Id { get; set; }
        public Guid Action { get; set; }
        public Guid Token { get; set; }
        public int Version { get; set; }
        public int[] Take { get; set; }
        public int Seconds { get; set; }
        public Body Body { get; set; }
        public NetDataWriter Packet(int id)
        {
            var w = new NetDataWriter();
            w.Put(id);
            w.Put(JsonSerializer.SerializeToUtf8Bytes(this));
            return w;
        }
        public static Message Read(NetDataReader reader)
        {
            if (reader == null || reader.AvailableBytes is < 2 or > 2048) return null;
            try { return JsonSerializer.Deserialize<Message>(reader.GetRemainingBytesSpan()); }
            catch (JsonException) { return null; }
        }
    }
}
