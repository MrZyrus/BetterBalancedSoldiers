#nullable disable
using Common;
using Common.Components;

namespace BetterBalancedSoldiers
{
    public class TargetStatsComponent: RangeComponent
    {
        public TargetStatsComponent(float minimum, float value, float maximum) : base(minimum, value, maximum) {}

        public TargetStatsComponent(float value) : base(value, value, value) {}

        public TargetStatsComponent() {}

        protected override IRange Clone()
        {
            return new TargetStatsComponent(Minimum, Value, Maximum);
        }
    }
}