/// <summary>
/// One source of truth for the open patient's vitals, so the oximeter,
/// stethoscope, ECG and thermometer can never show different numbers.
/// Case 1 values are in OSCECaseProfile; other cases set theirs in Resources/OSCECases.
/// </summary>
public static class OSCEPatientVitals
{
    public static int HeartRateBpm => OSCECaseProfile.Current.heartRateBpm;
    public static int SpO2Percent => OSCECaseProfile.Current.spO2Percent;
    public static string TemperatureC => OSCECaseProfile.Current.temperatureC;
    public static string BloodPressure => OSCECaseProfile.Current.bloodPressure;
}
