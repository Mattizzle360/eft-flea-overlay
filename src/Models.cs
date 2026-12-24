using System;
using System.Collections.Generic;

namespace TarkovOverlay
{
    public class FleaItemResult
    {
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

        public bool IsLiveFleaOffer
        {
            get { return !IsFleaBanned && LastLowPrice > 0; }
        }

        public bool HasFleaPrice
        {
            get { return !IsFleaBanned && FleaSellPrice > 0; }
        }

        public bool HasTraderPrice
        {
            get { return BestTraderPriceRub > 0 && !string.IsNullOrEmpty(BestTraderName); }
        }

        public bool IsSellableAnywhere
        {
            get { return HasFleaPrice || HasTraderPrice; }
        }

        public int HighestSellPrice
        {
            get { return Math.Max(FleaSellPrice, BestTraderPriceRub); }
        }

        public int BestPricePerSlot
        {
            get { return HighestSellPrice / Slots; }
        }

        // True when the best trader pays more than or equal to the lowest current Flea offer (or item cannot be sold on Flea)
        public bool TraderBeatsFlea
        {
            get
            {
                if (!HasTraderPrice) return false;
                if (!HasFleaPrice) return true;
                return BestTraderPriceRub >= FleaSellPrice;
            }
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
        public List<string> RecentSearches { get; set; }

        public OverlayState()
        {
            Left = 24;
            Top = 24;
            Width = 400;
            Height = 460;
            Opacity = 0.94;
            GameMode = "regular";
            HighlightPerSlotThreshold = 20000;
            RecentSearches = new List<string>();
        }
    }
}
