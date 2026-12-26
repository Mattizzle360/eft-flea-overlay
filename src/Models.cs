using System;
using System.Collections.Generic;

namespace TarkovOverlay
{
    public class FleaItemResult
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string ShortName { get; set; }
        public int LastLowPrice { get; set; }
        public int Low24hPrice { get; set; }
        public int Avg24hPrice { get; set; }
        public int BasePrice { get; set; }
        public int LastOfferCount { get; set; }
        public DateTime? LastScanUtc { get; set; }

        public int BestTraderPriceRub { get; set; }
        public int BestTraderNativePrice { get; set; }
        public string BestTraderCurrency { get; set; }
        public string BestTraderName { get; set; }

        // Gun & Weapon Mod / Mechanic trade properties
        public bool IsGun { get; set; }
        public bool IsPreset { get; set; }
        public bool IsWeaponMod { get; set; }
        public int MechanicPriceRub { get; set; }
        public int MechanicDefaultBuildPriceRub { get; set; }
        public int DefaultModCount { get; set; }

        public int Width { get; set; }
        public int Height { get; set; }
        public bool IsFleaBanned { get; set; }

        public int Slots
        {
            get
            {
                int s = Width * Height;
                return s > 0 ? s : 1;
            }
        }

        // Most recent lowest active offer being listed on the Flea Market
        public int FleaSellPrice
        {
            get
            {
                if (IsFleaBanned) return 0;
                if (LastLowPrice > 0) return LastLowPrice;
                return Low24hPrice;
            }
        }

        // Flea listing fee for one unit at FleaSellPrice (filled in by TarkovApiService; base rate, no hideout/skill discount)
        public int FleaFeeRub { get; set; }

        // What actually lands in your stash after paying the listing fee. Can be negative on badly overpriced junk.
        public int FleaNetPrice
        {
            get { return FleaSellPrice - FleaFeeRub; }
        }

        public bool IsLiveFleaOffer
        {
            get { return !IsFleaBanned && LastLowPrice > 0; }
        }

        public bool HasFleaPrice
        {
            get { return !IsFleaBanned && FleaSellPrice > 0; }
        }

        // For base guns (non-presets), use the default assembled build Mechanic price if higher than bare receiver.
        // Presets already have their full assembled Mechanic price in BestTraderPriceRub / MechanicPriceRub.
        public int EffectiveBestTraderPriceRub
        {
            get
            {
                int best = BestTraderPriceRub;
                if (IsGun && !IsPreset && MechanicDefaultBuildPriceRub > best)
                {
                    return MechanicDefaultBuildPriceRub;
                }
                return best;
            }
        }

        public string EffectiveBestTraderName
        {
            get
            {
                if (IsGun && !IsPreset && MechanicDefaultBuildPriceRub > 0 && MechanicDefaultBuildPriceRub >= BestTraderPriceRub)
                {
                    return DefaultModCount > 0 ? string.Format("Mechanic (stock+{0})", DefaultModCount) : "Mechanic";
                }
                return BestTraderName;
            }
        }

        public bool HasTraderPrice
        {
            get { return EffectiveBestTraderPriceRub > 0 && !string.IsNullOrEmpty(EffectiveBestTraderName); }
        }

        public bool IsSellableAnywhere
        {
            get { return HasFleaPrice || HasTraderPrice; }
        }

        public int HighestSellPrice
        {
            get { return Math.Max(0, Math.Max(HasFleaPrice ? FleaNetPrice : 0, EffectiveBestTraderPriceRub)); }
        }

        public int BestPricePerSlot
        {
            get { return HighestSellPrice / Slots; }
        }

        public bool TraderBeatsFlea
        {
            get
            {
                if (!HasTraderPrice) return false;
                if (!HasFleaPrice) return true;
                return EffectiveBestTraderPriceRub >= FleaNetPrice;
            }
        }
    }

    public class ModdedGunMechanicResult
    {
        public FleaItemResult BaseGun { get; set; }
        public List<FleaItemResult> DetectedMods { get; set; }
        public int BaseGunMechanicRub { get; set; }
        public int ModsMechanicRub { get; set; }
        public int TotalMechanicRub { get { return BaseGunMechanicRub + ModsMechanicRub; } }

        public ModdedGunMechanicResult()
        {
            DetectedMods = new List<FleaItemResult>();
        }
    }

    public class OverlayState
    {
        public double Left { get; set; }
        public double Top { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public double Opacity { get; set; }
        public string GameMode { get; set; } // "regular" (PvP) or "pve"
        public int HighlightPerSlotThreshold { get; set; }
        public string SelectedMapName { get; set; }
        public bool AutoDeleteScreenshots { get; set; }
        public double MapWidth { get; set; }  // 0 = size the map window automatically
        public double MapHeight { get; set; }
        public bool HoverPricesEnabled { get; set; } // Off by default: the map is the main feature
        public List<string> PinnedTasks { get; set; }
        public List<string> RecentSearches { get; set; }

        public OverlayState()
        {
            Left = 24;
            Top = 24;
            Width = 400;
            Height = 460;
            Opacity = 0.96;
            GameMode = "regular";
            HighlightPerSlotThreshold = 20000;
            SelectedMapName = "Customs";
            AutoDeleteScreenshots = false;
            HoverPricesEnabled = false;
            PinnedTasks = new List<string>();
            RecentSearches = new List<string>();
        }
    }
}
