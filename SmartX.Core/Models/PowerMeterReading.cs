namespace SmartX.Core
{
    public struct PowerMeterReading : IEquatable<PowerMeterReading>
    {
        public double Wattage { get; set; }
        public double Voltage { get; set; }

        public PowerMeterReading(double wattage, double voltage)
        {
            Wattage = wattage;
            Voltage = voltage;
        }

        public static PowerMeterReading operator +(PowerMeterReading a, PowerMeterReading b)
        {
            return new PowerMeterReading(a.Wattage + b.Wattage, (a.Voltage + b.Voltage) / 2.0);
        }

        public static PowerMeterReading operator -(PowerMeterReading a, PowerMeterReading b)
        {
            return new PowerMeterReading(Math.Abs(a.Wattage - b.Wattage), Math.Abs(a.Voltage - b.Voltage));
        }

        public static bool operator ==(PowerMeterReading a, PowerMeterReading b) => a.Wattage == b.Wattage && a.Voltage == b.Voltage;
        public static bool operator !=(PowerMeterReading a, PowerMeterReading b) => !(a == b);

        public override bool Equals(object? obj) => obj is PowerMeterReading reading && this == reading;
        public bool Equals(PowerMeterReading other) => this == other;
        public override int GetHashCode() => HashCode.Combine(Wattage, Voltage);
        public override string ToString() => $"{Wattage}W @ {Voltage}V";
    }
}