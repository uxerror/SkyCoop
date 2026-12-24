using System;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Carcass
{
    // Admission limits for this optional protocol, in native units and game hours.
    // The modified burn rate is measured on the placed item.
    public static class GroundLampFuel
    {
        public const string LampField="m_KeroseneLampItemSerialized", Volume="m_CurrentFuelLitersProxy";
        public const string Burn="SkyCoopGround35Burn", Debt="SkyCoopGround35Debit";
        public const long MaxUnits=16_000_000_000;
        public const double MaxHours=168;
        public static bool FitsPacket(string json) => !string.IsNullOrEmpty(json) &&
            json.Length<ushort.MaxValue && Encoding.UTF8.GetByteCount(json)<ushort.MaxValue;
        public static bool ClockValid(float h) => h>=0 && h<=1_048_576;
        public static bool UnitsValid(long n) => n>0 && n<=MaxUnits;
        public static bool TryDuration(long units,long rate,double debit,out double hours)
        {
            hours=0;
            if (!UnitsValid(units) || !UnitsValid(rate) || !(debit>=0 && debit<1)) return false;
            hours=(units-debit)/rate;
            return hours>0 && hours<=MaxHours;
        }

        // First representable host clock reading at or after expiry. Compare
        // differences so even an interval smaller than a double ULP at start survives.
        public static float Finish(float start,double hours)
        {
            float end=(float)(start+hours);
            return (double)end-start<hours ? MathF.BitIncrement(end) : end;
        }

        // A case-insensitive native reader must see the same member we validate.
        static bool Unambiguous(JsonObject obj,string name)
        {
            foreach(var pair in obj)
                if (pair.Key!=name && string.Equals(pair.Key,name,StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        public static bool TryReadLamp(string inner,out JsonObject lamp,out long units)
        {
            lamp=null;units=0;
            if (string.IsNullOrEmpty(inner) || inner.Length>65535) return false;
            try {
                lamp=JsonNode.Parse(inner) as JsonObject;
                if (lamp==null || !Unambiguous(lamp,Volume) || !Unambiguous(lamp,"m_OnProxy") ||
                    !Unambiguous(lamp,"m_HoursPlayed")) return false;
                if (lamp.ContainsKey("m_OnProxy") && !(lamp["m_OnProxy"] is JsonValue on && on.TryGetValue<bool>(out _))) return false;
                if (lamp.ContainsKey("m_HoursPlayed") && !(lamp["m_HoursPlayed"] is JsonValue time &&
                    time.TryGetValue<float>(out var h) && float.IsFinite(h) && h>=0)) return false;
                return TryUnits(lamp,out units) && UnitsValid(units);
            } catch(JsonException) { return false; }
              catch(ArgumentException) { return false; } // Includes duplicate JSON keys.
              catch(InvalidOperationException) { return false; }
        }

        // The native volume has a JSON converter. Admit an exact integer
        // scalar only when the sender also verifies it against the native proxy.
        public static bool TryUnits(JsonObject lamp,out long units)
        {
            units=0;
            var value=lamp[Volume];
            if (value is JsonObject volume) {
                if (!Unambiguous(volume,"m_Units")) return false;
                value=volume["m_Units"];
            }
            return value is JsonValue n && n.TryGetValue<long>(out units);
        }

        public static void SetUnits(JsonObject lamp,long units)
        {
            if (lamp[Volume] is JsonObject volume) volume["m_Units"]=units;
            else lamp[Volume]=units;
        }

        public static bool TryRead(string json,out JsonObject gear,out JsonObject lamp,out long units)
        {
            gear=null;lamp=null;units=0;
            if (!FitsPacket(json)) return false;
            try {
                gear=JsonNode.Parse(json) as JsonObject;
                return gear!=null && Unambiguous(gear,LampField) && gear[LampField] is JsonValue field &&
                    field.TryGetValue<string>(out var inner) && TryReadLamp(inner,out lamp,out units);
            } catch(JsonException) { return false; }
              catch(ArgumentException) { return false; }
              catch(InvalidOperationException) { return false; }
        }

        public static bool TryBurn(JsonObject lamp,long units,out long rate,out double debit,out double hours)
        {
            rate=0;debit=0;hours=0;
            return lamp[Burn] is JsonValue r && r.TryGetValue<long>(out rate) &&
                lamp[Debt] is JsonValue d && d.TryGetValue<double>(out debit) &&
                TryDuration(units,rate,debit,out hours);
        }
    }
}
