using System;

/// <summary>
/// Conservative evaluator-side mapping from instrument evidence to the
/// existing clinically approved rubric. It does not change rubric definitions or
/// assign scores. Empty mappings are intentional gaps that require future
/// clinician/rubric review.
/// </summary>
public static class OSCEExaminationRubricMap
{
    public static string GetCriterionId(string instrumentUsed, string examinationType)
    {
        if (EqualsValue(instrumentUsed, OSCEInstrumentId.VisualInspection) &&
            EqualsValue(examinationType, OSCEExaminationType.GeneralInspection))
            return "P01";

        if (EqualsValue(instrumentUsed, OSCEInstrumentId.ManualExamination) &&
            EqualsValue(examinationType, OSCEExaminationType.HandsAndCapillaryRefill))
            return "P02";

        if (EqualsValue(instrumentUsed, OSCEInstrumentId.ManualExamination) &&
            EqualsValue(examinationType, OSCEExaminationType.RadialPulse))
            return "P03";

        if (EqualsValue(instrumentUsed, OSCEInstrumentId.BloodPressureMonitor) &&
            EqualsValue(examinationType, OSCEExaminationType.BloodPressure))
            return "P04";

        if (EqualsValue(instrumentUsed, OSCEInstrumentId.ManualExamination) &&
            EqualsValue(examinationType, OSCEExaminationType.CarotidPulse))
            return "P05";

        if (EqualsValue(instrumentUsed, OSCEInstrumentId.VisualInspection) &&
            EqualsValue(examinationType, OSCEExaminationType.JugularVenousPressure))
            return "P06";

        if (EqualsValue(instrumentUsed, OSCEInstrumentId.ManualExamination) &&
            EqualsValue(examinationType, OSCEExaminationType.ApexBeat))
            return "P07";

        if (EqualsValue(instrumentUsed, OSCEInstrumentId.ManualExamination) &&
            EqualsValue(examinationType, OSCEExaminationType.HeavesAndThrills))
            return "P08";

        if (EqualsValue(instrumentUsed, OSCEInstrumentId.Stethoscope) &&
            EqualsValue(examinationType, OSCEExaminationType.CardiacAuscultation))
            return "P09";

        if (EqualsValue(instrumentUsed, OSCEInstrumentId.Stethoscope) &&
            EqualsValue(examinationType, OSCEExaminationType.RespiratoryAuscultation))
            return "P10";

        if (EqualsValue(instrumentUsed, OSCEInstrumentId.ManualExamination) &&
            EqualsValue(examinationType, OSCEExaminationType.AnkleOedema))
            return "P11";

        // Pulse oximetry and ECG have no direct criterion in the current
        // physical-examination rubric. Do not award them proxy credit.
        return string.Empty;
    }

    /// <summary>
    /// Returns the authoritative structured-event path for a physical rubric
    /// criterion. The runtime bridge uses this instead of accepting arbitrary
    /// instrument/type pairs from UI code.
    /// </summary>
    public static bool TryGetPath(
        string criterionId,
        out string instrumentUsed,
        out string examinationType,
        out string defaultLocation)
    {
        instrumentUsed = string.Empty;
        examinationType = string.Empty;
        defaultLocation = string.Empty;

        switch (criterionId)
        {
            case "P01":
                instrumentUsed = OSCEInstrumentId.VisualInspection;
                examinationType = OSCEExaminationType.GeneralInspection;
                defaultLocation = "whole_patient";
                break;
            case "P02":
                instrumentUsed = OSCEInstrumentId.ManualExamination;
                examinationType = OSCEExaminationType.HandsAndCapillaryRefill;
                defaultLocation = "hands_and_fingernail_beds";
                break;
            case "P03":
                instrumentUsed = OSCEInstrumentId.ManualExamination;
                examinationType = OSCEExaminationType.RadialPulse;
                defaultLocation = "radial_wrist";
                break;
            case "P04":
                instrumentUsed = OSCEInstrumentId.BloodPressureMonitor;
                examinationType = OSCEExaminationType.BloodPressure;
                defaultLocation = "left_upper_arm";
                break;
            case "P05":
                instrumentUsed = OSCEInstrumentId.ManualExamination;
                examinationType = OSCEExaminationType.CarotidPulse;
                defaultLocation = "right_carotid_pulse";
                break;
            case "P06":
                instrumentUsed = OSCEInstrumentId.VisualInspection;
                examinationType = OSCEExaminationType.JugularVenousPressure;
                defaultLocation = "right_internal_jugular_vein";
                break;
            case "P07":
                instrumentUsed = OSCEInstrumentId.ManualExamination;
                examinationType = OSCEExaminationType.ApexBeat;
                defaultLocation = "fifth_intercostal_midclavicular";
                break;
            case "P08":
                instrumentUsed = OSCEInstrumentId.ManualExamination;
                examinationType = OSCEExaminationType.HeavesAndThrills;
                defaultLocation = "precordium";
                break;
            case "P09":
                instrumentUsed = OSCEInstrumentId.Stethoscope;
                examinationType = OSCEExaminationType.CardiacAuscultation;
                defaultLocation = "four_cardiac_valve_areas";
                break;
            case "P10":
                instrumentUsed = OSCEInstrumentId.Stethoscope;
                examinationType = OSCEExaminationType.RespiratoryAuscultation;
                defaultLocation = "bilateral_lung_fields";
                break;
            case "P11":
                instrumentUsed = OSCEInstrumentId.ManualExamination;
                examinationType = OSCEExaminationType.AnkleOedema;
                defaultLocation = "bilateral_ankles";
                break;
            default:
                return false;
        }

        return GetCriterionId(instrumentUsed, examinationType) == criterionId;
    }

    public static string GetCriterionId(OSCEExaminationRecord record)
    {
        return record == null
            ? string.Empty
            : GetCriterionId(record.instrumentUsed, record.examinationType);
    }

    public static bool CanSupportCriterion(
        OSCEExaminationRecord record, string criterionId)
    {
        string mapped = GetCriterionId(record);
        return !string.IsNullOrEmpty(mapped) &&
               string.Equals(mapped, criterionId, StringComparison.Ordinal);
    }

    private static bool EqualsValue(string left, string right)
    {
        return string.Equals(left?.Trim(), right, StringComparison.OrdinalIgnoreCase);
    }
}
