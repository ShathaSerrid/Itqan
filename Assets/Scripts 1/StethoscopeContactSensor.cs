using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

public class StethoscopeContactSensor : MonoBehaviour, IOSCEHoldInPlace
{
    [SerializeField] private BoxCollider heart;
    [SerializeField] private BoxCollider leftLung;
    [SerializeField] private BoxCollider rightLung;
    [SerializeField, Min(0.02f)] private float highlightDistance = 0.13f;
    [SerializeField, Min(0f)] private float heartProximity = 0.045f;
    [SerializeField, Min(0.5f)] private float minimumListenSeconds = 2f;
    [Tooltip("Hold the stethoscope with the chest piece facing away from you (toward the patient).")]
    [SerializeField] private bool flipInHand = true;

    private static readonly string[] ListeningLabels =
    {
        "AORTIC AREA", "PULMONARY AREA", "TRICUSPID AREA", "MITRAL AREA",
        "LEFT LUNG SOUNDS", "RIGHT LUNG SOUNDS"
    };
    public enum Site { Heart, LeftLung, RightLung }
    public event System.Action<Site> SiteCompleted;

    private int practiceSite = -1;
    private bool practiceMode;
    public BoxCollider GetSiteCollider(Site site) => site switch
    {
        Site.Heart => zones != null && zones.Length > 0 ? zones[0] : heart,
        Site.LeftLung => zones != null && zones.Length > 4 ? zones[4] : leftLung,
        Site.RightLung => zones != null && zones.Length > 5 ? zones[5] : rightLung,
        _ => null
    };

    public void BeginPracticeSite(Site site)
    {
        practiceMode = true;
        practiceSite = site switch
        {
            Site.Heart => 0,
            Site.LeftLung => 4,
            Site.RightLung => 5,
            _ => -1
        };
        EnsureZoneStorage();
        if (practiceSite >= 0 && practiceSite < completedZones.Length)
            completedZones[practiceSite] = false;
        evaluationZone = -1;
        evaluationContactSeconds = 0f;
        ClearFeedback();
    }

    /// <summary>Back to normal use after the tutorial's step-by-step sites.</summary>
    public void EndPractice()
    {
        practiceMode = false;
        practiceSite = -1;
        evaluationZone = -1;
        evaluationContactSeconds = 0f;
        ClearFeedback();
    }

    private BoxCollider[] zones;
    private AudioClip[] clips;
    private SphereCollider chestPiece;
    private XRGrabInteractable xrGrab;
    private OSCEEquipmentDesktopGrab desktopGrab;
    private AudioSource audioSource;
    private OSCEExaminationMarker marker;
    private OSCEExaminationMarker chestPieceRing;
    private OSCEExaminationMarker[] guideMarkers;
    private TextMesh[] guideLabels;
#if ITQAN_STETHOSCOPE
    private OSCEStethoscopeTube tube;
#endif
    private TextMesh readout;
    private bool suppressed;
    private bool[] completedZones;
    private float nearbyInvalidSeconds;
    private bool examinationActive;
    private bool cardiovascularExamination;
    private bool desktopContact;

    public bool SupportsCardiacContext => heart != null;
    private int nearbyInvalidZone = -1;
    private int evaluationZone = -1;
    private float evaluationContactSeconds;
    public bool SupportsFourAreaCardiacExamination => heart != null;
    public bool SupportsBilateralLungExamination => leftLung != null && rightLung != null;
    public string BedsideStatus { get; private set; } = "Stethoscope ready";
    public float BedsideProgress { get; private set; }
    public bool BedsideCompleted { get; private set; }
    public bool HoldInPlace => restingZone >= 0 ||
                               (examinationActive && desktopContact &&
                                !UnityEngine.XR.XRSettings.isDeviceActive);

    // In the headset the chest piece settles on the skin by itself and keeps listening
    // hands-free. Following the hand, it sank into the body and left when released.
    private int restingZone = -1, leavingZone = -1;
    private Rigidbody equipmentBody;

    /// <summary>The chest piece is resting on the patient with nobody holding it.</summary>
    public bool IsResting => restingZone >= 0;

    private void SettleOn(int zone)
    {
        restingZone = zone;
        if (xrGrab && xrGrab.isSelected && xrGrab.interactionManager)
            xrGrab.interactionManager.CancelInteractableSelection(
                (UnityEngine.XR.Interaction.Toolkit.Interactables.IXRSelectInteractable)xrGrab);
        PlaceOnZone(zone);
    }

    /// <summary>Puts the chest piece flat on the skin; follows breathing and posture.</summary>
    private void PlaceOnZone(int zone)
    {
        Transform skin = zones[zone].transform, tool = Equipment;
        tool.rotation = Quaternion.LookRotation(skin.forward, skin.up);
        tool.position += GuidePosition(zones[zone]) - chestPiece.transform.TransformPoint(chestPiece.center);
        if (!equipmentBody) equipmentBody = tool.GetComponent<Rigidbody>();
        if (equipmentBody)
        {
            equipmentBody.position = tool.position;
            equipmentBody.rotation = tool.rotation;
            if (!equipmentBody.isKinematic)
            {
                // Gravity must not build up speed while it rests on the skin.
                equipmentBody.linearVelocity = Vector3.zero;
                equipmentBody.angularVelocity = Vector3.zero;
            }
        }
    }

    public Transform Equipment => transform.parent;
    public Transform PatientTarget => heart != null ? heart.transform : null;

    /// <summary>
    /// Resets the observable bedside examination state when the consultation UI
    /// presents the instrument. The runtime bridge remains the sole logging
    /// authority so opening the bedside view cannot create duplicate evidence.
    /// </summary>
    public void BeginExamination(OSCEExaminationLog _, bool cardiovascular)
    {
        FinishEvaluationObservation(true);
        EnsureZoneStorage();
        examinationActive = true;
        cardiovascularExamination = cardiovascular;
        BedsideCompleted = false;
        BedsideProgress = 0f;
        BedsideStatus = cardiovascular
            ? "Listen at the four highlighted cardiac areas"
            : "Listen at the highlighted left and right lung fields";

        if (cardiovascular)
        {
            for (int i = 0; i < 4; i++) completedZones[i] = false;
        }
        else
        {
            completedZones[4] = false;
            completedZones[5] = false;
        }
    }

    /// <summary>
    /// Arms all auscultation sites when the station exposes the instrument
    /// directly. Completion still requires two seconds at each real site.
    /// </summary>
    public void BeginExamination(OSCEExaminationLog _)
    {
        FinishEvaluationObservation(true);
        EnsureZoneStorage();
        ResetCompletedZones();
        examinationActive = true;
        cardiovascularExamination = true;
        BedsideCompleted = false;
        BedsideProgress = 0f;
        BedsideStatus = "Listen at the highlighted auscultation sites";
    }

    private void UpdateEvaluationObservation(int closest, bool contact, float deltaSeconds)
    {
        if (contact && closest >= 0)
        {
            CommitNearbyInvalidPlacement();
            nearbyInvalidZone = -1;
            nearbyInvalidSeconds = 0f;

            if (completedZones != null && completedZones[closest])
            {
                if (evaluationZone >= 0 && evaluationZone != closest)
                    EndCurrentPoint("Stethoscope contact moved before the minimum listening time was reached.");
                return;
            }

            if (evaluationZone != closest)
            {
                if (evaluationZone >= 0)
                    EndCurrentPoint("Stethoscope contact moved before the minimum listening time was reached.");

                evaluationZone = closest;
                evaluationContactSeconds = 0f;
                if (!practiceMode)
                    OSCEExaminationRuntimeBridge.Active?.BeginStethoscopePoint(
                        ExaminationType(closest), AnatomicalLocation(closest));
            }

            evaluationContactSeconds += Mathf.Max(0f, deltaSeconds);
            if (evaluationContactSeconds < minimumListenSeconds)
                return;

            if (practiceMode)
            {
                if (completedZones != null)
                    completedZones[closest] = true;
                SiteCompleted?.Invoke(closest switch
                {
                    4 => Site.LeftLung,
                    5 => Site.RightLung,
                    _ => Site.Heart
                });
                evaluationZone = -1;
                evaluationContactSeconds = 0f;
                return;
            }

            bool completed = OSCEExaminationRuntimeBridge.Active?.CompleteStethoscopePoint(
                ExaminationType(closest),
                AnatomicalLocation(closest),
                PointFinding(closest)) == true;
            if (completed && completedZones != null)
            {
                completedZones[closest] = true;
                UpdateCompletionState();
            }
            evaluationZone = -1;
            evaluationContactSeconds = 0f;
            return;
        }

        if (evaluationZone >= 0)
            EndCurrentPoint("Stethoscope contact ended before the minimum listening time was reached.");

        if (closest < 0)
        {
            CommitNearbyInvalidPlacement();
            nearbyInvalidZone = -1;
            nearbyInvalidSeconds = 0f;
            return;
        }

        if (nearbyInvalidZone != closest)
        {
            CommitNearbyInvalidPlacement();
            nearbyInvalidZone = closest;
            nearbyInvalidSeconds = 0f;
        }
        nearbyInvalidSeconds += Mathf.Max(0f, deltaSeconds);
    }

    private void FinishEvaluationObservation(bool includeInvalidPlacement)
    {
        if (evaluationZone >= 0)
            EndCurrentPoint("Instrument use ended before the minimum listening time was reached.");
        if (includeInvalidPlacement)
            CommitNearbyInvalidPlacement();
        nearbyInvalidZone = -1;
        nearbyInvalidSeconds = 0f;
    }

    private void EndCurrentPoint(string reason)
    {
        int zone = evaluationZone;
        evaluationZone = -1;
        evaluationContactSeconds = 0f;
        if (zone < 0)
            return;
        if (!practiceMode)
            OSCEExaminationRuntimeBridge.Active?.EndStethoscopePoint(
                ExaminationType(zone), AnatomicalLocation(zone), reason);
        BedsideStatus = "Contact ended early — hold each target for " +
                         minimumListenSeconds.ToString("0.#") + " seconds";
    }

    private void CommitNearbyInvalidPlacement()
    {
        if (nearbyInvalidZone < 0 || nearbyInvalidSeconds < minimumListenSeconds)
            return;
        if (!practiceMode)
            OSCEExaminationRuntimeBridge.Active?.RecordIncorrectStethoscopePlacement(
                ExaminationType(nearbyInvalidZone), AnatomicalLocation(nearbyInvalidZone));
        BedsideStatus = "Move the chest piece onto a highlighted target";
    }

    private void UpdateCompletionState()
    {
        int first = cardiovascularExamination ? 0 : 4;
        int lastExclusive = cardiovascularExamination ? 4 : 6;
        int completed = 0;
        for (int i = first; i < lastExclusive; i++)
            if (completedZones[i]) completed++;

        int required = lastExclusive - first;
        BedsideProgress = completed / (float)required;
        if (completed >= required)
        {
            BedsideCompleted = true;
            BedsideProgress = 1f;
            BedsideStatus = cardiovascularExamination
                ? "COMPLETED — cardiac auscultation, all four areas"
                : "COMPLETED — lung auscultation, both lung fields";
        }
        else
        {
            BedsideStatus = completed + "/" + required +
                             " sites completed — continue to the next ring";
        }
    }

    private void UpdateTargetGuides()
    {
        if (guideMarkers == null || guideLabels == null || zones == null)
            return;

        Camera viewer = Camera.main;
        int first = cardiovascularExamination ? 0 : 4;
        int lastExclusive = cardiovascularExamination ? 4 : 6;
        for (int i = 0; i < zones.Length; i++)
        {
            bool visible = examinationActive && !suppressed &&
                           i >= first && i < lastExclusive && zones[i] != null;
            if (!visible)
            {
                guideMarkers[i]?.Hide();
                if (guideLabels[i] != null) guideLabels[i].gameObject.SetActive(false);
                continue;
            }

            BoxCollider zone = zones[i];
            Vector3 position = GuidePosition(zone);
            guideMarkers[i]?.Show(position, 0.038f, evaluationZone == i,
                completedZones != null && completedZones[i]);
            TextMesh label = guideLabels[i];
            label.gameObject.SetActive(true);
            Vector3 labelPosition = position + Vector3.up * 0.048f;
            if (viewer != null)
            {
                if (i < 4)
                {
                    float horizontal = (i == 0 || i == 2) ? -0.075f : 0.075f;
                    float vertical = i < 2 ? 0.04f : -0.035f;
                    labelPosition += viewer.transform.right * horizontal +
                                     viewer.transform.up * vertical;
                }
                else
                {
                    labelPosition += viewer.transform.right *
                                     (i == 4 ? -0.065f : 0.065f);
                }
                label.transform.position = labelPosition;
                Vector3 direction = label.transform.position - viewer.transform.position;
                if (direction.sqrMagnitude > 0.0001f)
                    label.transform.rotation = Quaternion.LookRotation(
                        direction, viewer.transform.up);
            }
            else
                label.transform.position = labelPosition;
        }

        if (evaluationZone >= first && evaluationZone < lastExclusive)
        {
            int completed = 0;
            for (int i = first; i < lastExclusive; i++)
                if (completedZones[i]) completed++;
            float siteProgress = Mathf.Clamp01(
                evaluationContactSeconds / Mathf.Max(minimumListenSeconds, 0.01f));
            BedsideProgress = (completed + siteProgress) / (lastExclusive - first);
            BedsideStatus = ListeningLabels[evaluationZone] + " — " +
                             Mathf.RoundToInt(siteProgress * 100f) + "%";
        }
    }

    private void TrySnapDesktopToVisibleGuide(ref Vector3 sensor, Camera camera, bool held)
    {
        if (UnityEngine.XR.XRSettings.isDeviceActive || held || !examinationActive ||
            camera == null || desktopGrab == null)
            return;
        if (Time.time - desktopGrab.LastReleaseTime > 0.65f)
            return;

        int first = cardiovascularExamination ? 0 : 4;
        int lastExclusive = cardiovascularExamination ? 4 : 6;
        int best = -1;
        float bestDistance = 70f;
        for (int i = first; i < lastExclusive; i++)
        {
            if (zones[i] == null || (completedZones != null && completedZones[i]))
                continue;
            Vector3 targetScreen = camera.WorldToScreenPoint(GuidePosition(zones[i]));
            if (targetScreen.z <= 0f)
                continue;
            float distance = Vector2.Distance(
                desktopGrab.LastReleaseScreenPosition, targetScreen);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }
        if (best < 0)
            return;
        Vector3 target = GuidePosition(zones[best]);
        desktopGrab.transform.position += target - sensor;
        sensor = chestPiece.transform.TransformPoint(chestPiece.center);
    }

    private static Vector3 GuidePosition(BoxCollider zone)
    {
        Vector3 front = zone.center + Vector3.forward * (zone.size.z * 0.5f + 0.012f);
        return zone.transform.TransformPoint(front);
    }

    private static string ExaminationType(int zone)
    {
        return zone >= 0 && zone < 4
            ? OSCEExaminationType.CardiacAuscultation
            : OSCEExaminationType.RespiratoryAuscultation;
    }

    private static string AnatomicalLocation(int zone)
    {
        switch (zone)
        {
            case 0: return "aortic_area";
            case 1: return "pulmonary_area";
            case 2: return "tricuspid_area";
            case 3: return "mitral_area";
            case 4: return "left_lung_field";
            default: return "right_lung_field";
        }
    }

    private static string PointFinding(int zone)
    {
        if (zone >= 0 && zone < 4)
            return OSCECaseProfile.Finding("heartPoint", "Normal simulated S1 and S2") +
                   $" at {OSCEPatientVitals.HeartRateBpm} bpm acquired at the " +
                   AnatomicalLocation(zone).Replace('_', ' ') + ".";
        return zone == 4
            ? OSCECaseProfile.Finding("leftLung", "Simulated breath sounds acquired at the left lung examination zone.")
            : OSCECaseProfile.Finding("rightLung", "Simulated breath sounds acquired at the right lung examination zone.");
    }

    private BoxCollider[] CreateFourCardiacZones()
    {
        // The existing combined heart collider is retained as a stable patient
        // anchor for the bedside camera, but it must not count as a valve area.
        heart.enabled = false;
        return new[]
        {
            CreateCardiacZone("Aortic_AuscultationZone", new Vector3(-0.032f, 0.035f, 0f)),
            CreateCardiacZone("Pulmonary_AuscultationZone", new Vector3(0.032f, 0.035f, 0f)),
            CreateCardiacZone("Tricuspid_AuscultationZone", new Vector3(-0.016f, -0.025f, 0f)),
            CreateCardiacZone("Mitral_AuscultationZone", new Vector3(0.055f, -0.045f, 0f))
        };
    }

    private BoxCollider CreateCardiacZone(string zoneName, Vector3 localPosition)
    {
        Transform existing = heart.transform.Find(zoneName);
        GameObject zoneObject;
        if (existing != null)
        {
            zoneObject = existing.gameObject;
        }
        else
        {
            zoneObject = new GameObject(zoneName);
            zoneObject.layer = heart.gameObject.layer;
            zoneObject.transform.SetParent(heart.transform, false);
        }

        zoneObject.transform.localPosition = localPosition;
        zoneObject.transform.localRotation = Quaternion.identity;
        BoxCollider zone = zoneObject.GetComponent<BoxCollider>();
        if (!zone) zone = zoneObject.AddComponent<BoxCollider>();
        zone.isTrigger = true;
        zone.size = new Vector3(0.043f, 0.043f, 0.035f);
        zone.center = Vector3.zero;
        return zone;
    }

    private void EnsureZoneStorage()
    {
        if (completedZones == null || completedZones.Length != 6)
            completedZones = new bool[6];
    }

    private void ResetCompletedZones()
    {
        if (completedZones == null)
            return;
        for (int i = 0; i < completedZones.Length; i++)
            completedZones[i] = false;
    }

    private void ClearFeedback()
    {
        marker?.Hide();
        chestPieceRing?.Hide();
        if (readout) readout.gameObject.SetActive(false);
        if (audioSource && audioSource.isPlaying) audioSource.Stop();
    }

    private void OnDisable()
    {
        restingZone = leavingZone = -1;
        FinishEvaluationObservation(true);
        ClearFeedback();
    }

    private void OnDestroy()
    {
        marker?.Dispose();
        chestPieceRing?.Dispose();
        if (clips == null) return;

        foreach (AudioClip clip in clips)
            if (clip) Destroy(clip);
    }

    private void LateUpdate()
    {
        if (zones == null)
            return;

#if ITQAN_STETHOSCOPE
        if (tube == null) InitializeModel();
#endif
        bool held = (xrGrab && xrGrab.isSelected) ||
            (!practiceMode && desktopGrab && desktopGrab.IsDragging);
        if (restingZone >= 0)
        {
            if (held || suppressed || !zones[restingZone])
            {
                leavingZone = held ? restingZone : -1; // do not snap straight back when picked up
                restingZone = -1;
            }
            else PlaceOnZone(restingZone);
        }
#if ITQAN_STETHOSCOPE
        tube?.Update(held || IsResting);
#endif
        UpdateTargetGuides();
        Vector3 sensor = chestPiece.transform.TransformPoint(chestPiece.center);
        Camera camera = Camera.main;
        TrySnapDesktopToVisibleGuide(ref sensor, camera, held);
        Vector3 towardViewer = camera ? (camera.transform.position - sensor).normalized : Vector3.forward;
        int closest = -1;
        float closestDistance = highlightDistance * highlightDistance;
        float closestCenter = float.PositiveInfinity;
        Vector3 scale = chestPiece.transform.lossyScale;
        float radius = chestPiece.radius * Mathf.Max(
            Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
        bool contact = false;
        int detectionFirst = examinationActive
            ? cardiovascularExamination ? 0 : 4
            : 0;
        int detectionLast = examinationActive
            ? cardiovascularExamination ? 4 : 6
            : zones.Length;
        for (int i = detectionFirst; i < detectionLast; i++)
        {
            if (practiceMode && i != practiceSite) continue;
            BoxCollider zone = zones[i];
            if (!zone || !zone.enabled || !zone.gameObject.activeInHierarchy)
                continue;

            float distance = (zone.ClosestPoint(sensor) - sensor).sqrMagnitude;
            float center = (zone.bounds.center - sensor).sqrMagnitude;
            float listeningRadius = radius + (i < 4 ? heartProximity : 0f);
            bool inRange = distance <= listeningRadius * listeningRadius;
            // Prefer a site that is actually in listening range over a merely
            // nearby highlight, then choose the closest eligible valve/lung.
            if (distance > highlightDistance * highlightDistance ||
                (contact && !inRange) ||
                (inRange == contact && (distance > closestDistance ||
                    (distance == closestDistance && center >= closestCenter))))
                continue;

            closest = i;
            closestDistance = distance;
            closestCenter = center;
            contact = inRange;
        }

        if (leavingZone >= 0 && (!contact || closest != leavingZone)) leavingZone = -1;
        if (UnityEngine.XR.XRSettings.isDeviceActive && held && contact && !suppressed && closest != leavingZone)
            SettleOn(closest);

        desktopContact = !held && contact;
        bool engaged = held || IsResting || (!UnityEngine.XR.XRSettings.isDeviceActive && contact);
        if (suppressed || !engaged)
        {
            desktopContact = false;
            FinishEvaluationObservation(true);
            ClearFeedback();
            return;
        }

        chestPieceRing.Show(sensor + towardViewer * 0.012f, 0.023f, false);

        UpdateEvaluationObservation(closest, contact, Time.deltaTime);
        if (closest >= 0)
        {
            BoxCollider target = zones[closest];
            Vector3 front = target.center + Vector3.forward * (target.size.z * 0.5f + 0.009f);
            marker.Show(target.transform.TransformPoint(front), 0.044f, contact);
        }
        else
        {
            marker.Hide();
        }

        readout.gameObject.SetActive(contact);
        if (contact)
        {
            Vector3 labelPosition = sensor + Vector3.up * 0.067f + towardViewer * 0.055f;
            readout.transform.SetPositionAndRotation(labelPosition,
                camera ? Quaternion.LookRotation(labelPosition - camera.transform.position, camera.transform.up) : transform.rotation);
            readout.text = ListeningLabels[closest];
            if (audioSource.clip != clips[closest] || !audioSource.isPlaying)
            {
                audioSource.clip = clips[closest];
                audioSource.Play();
            }
        }
        else if (audioSource.isPlaying)
        {
            audioSource.Stop();
        }
    }

    private void InitializeModel()
    {
#if ITQAN_STETHOSCOPE
        Transform gripRoot = transform.parent;
        var rope = gripRoot.GetComponentInChildren<SplineRope>();
        var bell = gripRoot.Find("Bell")?.GetComponent<SkinnedMeshRenderer>();
        if (!rope || !bell) return;

        // Match the sensor to the center of the posed mesh, including scene prefab overrides.
        var mesh = new Mesh();
        bell.BakeMesh(mesh);
        mesh.RecalculateBounds();
        Vector3 bellCenter = bell.transform.TransformPoint(mesh.bounds.center);
        Destroy(mesh);
        transform.position = bellCenter;
        if (xrGrab && xrGrab.attachTransform)
        {
            // Leave the diaphragm above and ahead of the hand.
            xrGrab.attachTransform.localPosition = transform.localPosition + new Vector3(0f, -0.043f, flipInHand ? 0.035f : -0.035f);
            if (flipInHand) xrGrab.attachTransform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        }
        tube = new OSCEStethoscopeTube(gripRoot, rope);
#endif
    }

    public void SetSuppressed(bool value)
    {
        if (value)
        {
            FinishEvaluationObservation(true);
            ResetCompletedZones();
            examinationActive = false;
        }
        suppressed = value;
        if (suppressed) ClearFeedback();
    }

    private void Awake()
    {
        chestPiece = GetComponent<SphereCollider>();
        if (!chestPiece || !heart || !leftLung || !rightLung)
            return;

        BoxCollider[] cardiacZones = CreateFourCardiacZones();
        zones = new[]
        {
            cardiacZones[0], cardiacZones[1], cardiacZones[2], cardiacZones[3],
            leftLung, rightLung
        };
        completedZones = new bool[zones.Length];
        guideMarkers = new OSCEExaminationMarker[zones.Length];
        guideLabels = new TextMesh[zones.Length];
        clips = new[]
        {
            OSCEAuscultationAudio.Heart(0), OSCEAuscultationAudio.Heart(1),
            OSCEAuscultationAudio.Heart(2), OSCEAuscultationAudio.Heart(3),
            OSCEAuscultationAudio.Lung(false), OSCEAuscultationAudio.Lung(true)
        };
        xrGrab = GetComponentInParent<XRGrabInteractable>();
        desktopGrab = GetComponentInParent<OSCEEquipmentDesktopGrab>();
        marker = new OSCEExaminationMarker(transform);
        chestPieceRing = new OSCEExaminationMarker(transform);
        for (int i = 0; i < zones.Length; i++)
        {
            guideMarkers[i] = new OSCEExaminationMarker(transform);
            GameObject guideLabel = new GameObject("Auscultation Target " + ListeningLabels[i]);
            guideLabel.transform.SetParent(transform, true);
            TextMesh text = guideLabel.AddComponent<TextMesh>();
            text.text = ListeningLabels[i];
            text.anchor = TextAnchor.MiddleCenter;
            text.alignment = TextAlignment.Center;
            text.fontSize = 48;
            text.characterSize = 0.0035f;
            text.color = new Color32(0xE8, 0xF5, 0xFF, 0xFF);
            guideLabel.SetActive(false);
            guideLabels[i] = text;
        }

        var label = new GameObject("Auscultation Result");
        label.transform.SetParent(transform, false);
        readout = label.AddComponent<TextMesh>();
        readout.anchor = TextAnchor.MiddleCenter;
        readout.alignment = TextAlignment.Center;
        readout.fontSize = 64;
        readout.characterSize = 0.024f;
        label.transform.localScale = Vector3.one * 0.14f;
        readout.color = new Color32(193, 240, 255, 255);
        label.SetActive(false);

        audioSource = gameObject.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;
        audioSource.loop = true;
        audioSource.spatialBlend = 0f;
        audioSource.volume = 0.85f;
    }
}
