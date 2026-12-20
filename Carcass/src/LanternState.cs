namespace Carcass
{
    public static class PlacedLantern
    {
        // Distinct versioned style tags for the three stock packet contexts.
        public const int Deposit=0x3501, LegacyWorld=0x3502, LegacyPickup=0x3503, World=0x3512, Pickup=0x3513;
        public static bool IsWorld(int style) => style is World or LegacyWorld;
        public static bool Reserved(int style) => IsWorld(style) || style is Deposit or Pickup or LegacyPickup;
    }

    // One publisher per local player. The existing held-gear packet is ordered with
    // scene transitions, disconnect visibility and the server's gear snapshot.
    public sealed class HeldLantern
    {
        public const string Gear = "GEAR_KeroseneLampB";
        public const int Lit = 1;
        public int Variant { get; private set; }
        float resendAt;

        public void Reset() { Variant = 0; resendAt = 0; }

        public bool Changed(string previous, string current, bool burning, float now)
        {
            if (current != Gear) {
                Reset();
                return previous != current;
            }
            int next = burning ? Lit : 0;
            if (current == previous && Variant == next && now < resendAt) return false;
            Variant = next;
            resendAt = now + 3;
            return true;
        }
    }
}
