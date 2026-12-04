using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using VehiclePhysics;
using VehiclePhysics.Timing;
using Perrinn.Drive424;
using Perrinn424.AutopilotSystem;

namespace Perrinn424.TelemetryLapSystem
{
    public class TelemetryLapWriter : VehicleBehaviour
    {
        [SerializeField]
        private bool log;

        [SerializeField]
        private LapTimer lapTimer;

        [SerializeField]
        private bool disableOnBuilds = true;

        [SerializeField]
        private Frequency frequency;

        private DataRow dataRow;
        private readonly Drive424LapEligibility eligibility = new Drive424LapEligibility();
        private BaseAutopilot autopilot;
        private Perrinn424Aerodynamics aerodynamics;
        private Perrinn424CollisionPenalty collisionDetector;
        private bool DetectingContact => collisionDetector != null && collisionDetector.IsDetectingBodyContact;
        private Perrinn424RuntimeSetup runtimeSetup;
        private Perrinn424RuntimeSetup.Setup observedSetup = new Perrinn424RuntimeSetup.Setup();
        private Drive424OfficialSetup officialSetup;
        private Drive424SetupReader setupReader;
        private Drive424LapSetup appliedSetup;
        private string appliedSetupHash;
        private bool PermittedSetupMatches(bool beginningLap=false)
        {
            var car=vehicle as Perrinn424CarController;
            if(car==null || appliedSetup==null || appliedSetupHash==null)return false;
            if(setupReader==null)setupReader=new Drive424SetupReader(car);
            return setupReader.Capture() && setupReader.FrozenMatches && !car.TrackGripModified
                && (beginningLap ? car.RequestedSteeringModel==Drive424SteeringModel.V2 : !car.DirectRackSelected)
                && Perrinn424RuntimeSetup.CaptureSetup(car,aerodynamics,observedSetup)
                && Drive424LapSetup.Permitted(officialSetup,observedSetup,car.reverseGearLimiter,car.tractionSlipTarget,car.tractionStrength,car.brakingSlipTarget,car.brakingStrength,5,Drive424SetupReader.PushrodShims(setupReader.FrontLeft,true),Drive424SetupReader.PushrodShims(setupReader.RearLeft,false))
                && appliedSetup.Matches(observedSetup,car.reverseGearLimiter,setupReader.ColourId,car.tractionSlipTarget,car.tractionStrength,car.brakingSlipTarget,car.brakingStrength,Drive424SetupReader.PushrodShims(setupReader.FrontLeft,true),Drive424SetupReader.PushrodShims(setupReader.RearLeft,false),car);
        }
        private Drive424LapSession session;
        private bool recordingInitialized;
        private int lapBoundaryFrame;
        private const int MaxTowSamples = 180000;
        private const int TowStepsPerSample = 8;
        private int towStepsInSample;
        private const float TowLimit = 0.01f;
        private readonly List<float> towSamples = new List<float>();
        private float towPeak;
        private bool towIncomplete;

        private void RecordTow(float dragReduction)
        {
            if (!file.IsRecordingReady || towIncomplete) return;
            if ((towStepsInSample == 0 && towSamples.Count >= MaxTowSamples) ||
                float.IsNaN(dragReduction) || dragReduction < 0 || dragReduction > 0.20f)
            {
                towIncomplete = true;
                return;
            }
            if (towStepsInSample == 0) towSamples.Add(dragReduction);
            else
            {
                int index = towSamples.Count - 1;
                towSamples[index] = Mathf.Max(towSamples[index], dragReduction);
            }
            towStepsInSample = (towStepsInSample + 1) % TowStepsPerSample;
            towPeak = Mathf.Max(towPeak, dragReduction);
        }

        private bool OfficialSetupMatches(bool beginningLap = false)
        {
            var car = vehicle as Perrinn424CarController;
            return session != null && officialSetup != null && car != null
                && !car.TrackGripModified
                && (beginningLap ? car.RequestedSteeringModel == Drive424SteeringModel.V2 : !car.DirectRackSelected)
                && Perrinn424RuntimeSetup.CaptureSetup(car, aerodynamics, observedSetup)
                && officialSetup.runtimeSetup.Matches(observedSetup)
                && car.reverseGearLimiter == officialSetup.reverseGearLimiter;
        }
        private void ObserveEligibility() { eligibility.Observe(autopilot == null || autopilot.IsOn, OfficialSetupMatches(), PermittedSetupMatches()); }
        private void SetupApplying(Perrinn424CarController car) { if(vehicle==car)eligibility.Observe(false,false,false); }
        private void AutopilotChanged(bool active) { eligibility.Observe(active, OfficialSetupMatches(), PermittedSetupMatches()); }
        private float[] rowCache;

        [SerializeField]
        private Channels channels;

        private TelemetryLapFileWriter file;

        private List<TelemetryLapMetadata> telemetryLapMetadatas;

        public override void OnEnableVehicle()
        {
            if (disableOnBuilds && !Application.isEditor && Drive424LapSession.Current == null)
                {
                // OnDisableVehicle won't be called if the component is disabled here
                enabled = false;
                return;
                }

            Drive424CarSetupModel.Applying += SetupApplying;
            lapTimer.onBeginLap += LapBeginEventHandler;
            lapTimer.onLap += LapCompletedEventHandler;

            frequency.Reset();
            channels.Reset(vehicle);

            List<string> headers = new List<string>();
            List<string> units = new List<string>();
            GetHeadersAndUnits(headers, units);

            session = Drive424LapSession.Current;
            if (session?.competition != null) officialSetup = JsonUtility.FromJson<Drive424OfficialSetup>(session.competition.setupJson);
            autopilot = vehicle.GetComponentInChildren<BaseAutopilot>();
            aerodynamics = vehicle.GetComponentInChildren<Perrinn424Aerodynamics>();
            runtimeSetup = vehicle.GetComponentInChildren<Perrinn424RuntimeSetup>();
            if (autopilot != null) autopilot.OnStatusChanged += AutopilotChanged;
            if (runtimeSetup != null) runtimeSetup.ConfigurationChanged += ObserveEligibility;
            file = session == null ? new TelemetryLapFileWriter(headers, units)
                : new TelemetryLapFileWriter(headers, units, Drive424LapSession.DirectoryForDay);
            if (session != null)
            {
                if (aerodynamics != null) aerodynamics.TowApplied += RecordTow;
                collisionDetector = vehicle.GetComponent<Perrinn424CollisionPenalty>();
                if (collisionDetector != null) collisionDetector.BodyContact += eligibility.ObserveCollision;
            }
            recordingInitialized = true;

            telemetryLapMetadatas = new List<TelemetryLapMetadata>();
        }

        public override void OnDisableVehicle()
        {
            if (!recordingInitialized) return;
            if (aerodynamics != null) aerodynamics.TowApplied -= RecordTow;
            if (collisionDetector != null) collisionDetector.BodyContact -= eligibility.ObserveCollision;
            collisionDetector = null;
            if (autopilot != null) autopilot.OnStatusChanged -= AutopilotChanged;
            if (runtimeSetup != null) runtimeSetup.ConfigurationChanged -= ObserveEligibility;
            Drive424CarSetupModel.Applying -= SetupApplying;
            lapTimer.onBeginLap -= LapBeginEventHandler;
            lapTimer.onLap -= LapCompletedEventHandler;
            SaveOnAbruptExit();
            recordingInitialized = false;
        }

        private void GetHeadersAndUnits(List<string> headers, List<string> units)
        {
            var dataRowCount = DataRow.ParamCount;
            var channelsCount = channels.Length;
            int width = dataRowCount + channelsCount;

            rowCache = new float[width];

            headers.AddRange(DataRow.Headers);
            headers.AddRange(channels.GetHeaders());

            units.AddRange(DataRow.Units);
            units.AddRange(channels.Units);
        }


        private void LapBeginEventHandler()
        {
            lapBoundaryFrame = vehicle.telemetry.latest.frame;
            frequency.Reset();
            towSamples.Clear();
            towStepsInSample = 0;
            towPeak = 0;
            towIncomplete = false;
            var car=vehicle as Perrinn424CarController;
            if(setupReader==null && car!=null)setupReader=new Drive424SetupReader(car);
            appliedSetup=setupReader!=null && setupReader.Capture()?Drive424LapSetup.Capture(car,setupReader):null;
            appliedSetupHash=appliedSetup?.Fingerprint();
            eligibility.Begin(autopilot == null || autopilot.IsOn, OfficialSetupMatches(beginningLap: true), DetectingContact, PermittedSetupMatches(true));
            file.StartRecording();
            Log($"Recording at {file.TempFullPath}");
        }

        private void LapCompletedEventHandler(float lapTime, bool validBool, float[] sectors, bool[] validSectors)
        {
            ObserveEligibility();
            eligibility.ObserveCollisionCoverage(DetectingContact);
            Save(true, lapTime, () => {
                var metadata = CreateRegularLapMetadata(lapTime, sectors);
                metadata.validSectors = validSectors == null ? new bool[0] : validSectors.ToArray();
                metadata.valid = validBool && metadata.validSectors.Length == sectors.Length
                    && sectors.Length > 0 && metadata.validSectors.All(value => value);
                CompleteEligibility(metadata);
                return metadata;
            });
        }

        private void FixedUpdate()
        {
            if (!recordingInitialized || !file.IsRecordingReady) return;
            // ResetTime/ResetDistance update the next telemetry frame; latest can still
            // contain the previous lap when onBeginLap starts the new CSV.
            if (file.LineCount == 0 && vehicle.telemetry.latest.frame == lapBoundaryFrame) return;
            ObserveEligibility();
            eligibility.ObserveCollisionCoverage(DetectingContact);
            if (frequency.Update(Time.deltaTime))
            {
                channels.RefreshIfNeeded();
                WriteLine();
            }
        }

        private void WriteLine()
        {
            WriteDataRowInCache();
            WriteChannelsInCache();
            WriteCacheInFile();
        }

        private void WriteDataRowInCache()
        {
            Telemetry.DataRow telemetryDataRow = vehicle.telemetry.latest;

            dataRow.frame = telemetryDataRow.frame;
            dataRow.time = telemetryDataRow.time;
            dataRow.distance = telemetryDataRow.distance;
            dataRow.totalTime = telemetryDataRow.totalTime;
            dataRow.totalDistance = telemetryDataRow.totalDistance;
            dataRow.segmentNum = telemetryDataRow.segmentNum;
            dataRow.markers = telemetryDataRow.markers;
            dataRow.markerTime = telemetryDataRow.markerTime;
            dataRow.markerFlag = telemetryDataRow.markerFlag;

            rowCache[0] = dataRow.frame;
            rowCache[1] = (float)dataRow.time;
            rowCache[2] = (float)dataRow.distance;
            rowCache[3] = (float)dataRow.totalTime;
            rowCache[4] = (float)dataRow.totalDistance;
            rowCache[5] = dataRow.segmentNum;
            rowCache[6] = lapTimer.currentSector;
            rowCache[7] = dataRow.markers;
            rowCache[8] = dataRow.markerTime;
            rowCache[9] = Convert.ToSingle(dataRow.markerFlag);
        }

        private void WriteChannelsInCache()
        {
            for (int i = 0; i < channels.Length; i++)
            {
                rowCache[i + DataRow.ParamCount] = channels.GetValue(i);
            }
        }

        private void WriteCacheInFile()
        {
            file.WriteRow(rowCache);
        }

        private void Save(bool isCompleted, float lapTime, Func<TelemetryLapMetadata> createMetadata)
        {
            try
            {
                file.StopRecordingAndSaveFile(isCompleted, false, lapTime);
                TelemetryLapMetadata metadata = createMetadata();
                if (session != null && isCompleted)
                {
                    if (!towIncomplete && towSamples.Count > 0)
                    {
                        try
                        {
                            file.WriteTowSamples(towSamples);
                            metadata.towVersion = 1;
                            metadata.towCount = towSamples.Count;
                            metadata.towPeak = towPeak;
                        }
                        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                        {
                            Debug.LogWarning("Could not save Drive 424 tow data.");
                        }
                    }
                    metadata.eligible &= metadata.towVersion == 1 && towPeak <= TowLimit;
                }
                file.WriteMetadata(metadata);
                if (session == null) telemetryLapMetadatas.Add(metadata);
                Log($"File Saved at {file.FullPath}");
            }
            catch (Exception)
            {
                Debug.LogWarning($"Error saving {file.FullPath}. Disabling CSV writing");
                this.enabled = false;
            }
        }


        private TelemetryLapMetadata CreateRegularLapMetadata(float lapTime, float[] sectors)
        {
            return CreateCommonMetadata(lapTime, true, sectors.Length, sectors.ToArray()); //sectors.ToArray() => make copy
        }

        private TelemetryLapMetadata CreateUnfinishLapMetadata()
        {
            var completedSectors = lapTimer.currentValidSectors.Count(validSector => validSector);

            //if the sector is valid, get its time. Infinity otherwise
            var sectorsTime =
                lapTimer
                .currentValidSectors
                .Select((validSector, index) => validSector ? lapTimer.currentSectors[index] : float.PositiveInfinity)
                .ToArray();

            return CreateCommonMetadata(lapTimer.currentLapTime, false, completedSectors, sectorsTime);
        }

        private TelemetryLapMetadata CreateCommonMetadata(float lapTime, bool isCompleted, float completedSectors, float [] sectorsTime)
        {

            TelemetryLapMetadata metadata = new TelemetryLapMetadata()
            {
                trackName = SceneManager.GetActiveScene().name,
                fileFormatVersion = 2,
                frequency = frequency,
                lapIndex = vehicle.telemetry.latest.segmentNum,
                lapTime = lapTime,
                completed = isCompleted,
                completedSectors = completedSectors,
                sectorsTime = sectorsTime.ToArray(),
                headers = file.Headers.ToArray(),
                headerUnits = file.Units.ToArray(),
                channels = channels.GetHeaders().ToArray(),
                channelsFrequency = channels.Frequencies.ToArray(),
                count = file.LineCount,
                csvFile = file.CsvRelativePath,
                timeStamp = file.CompletedAt.ToUnixTimeSeconds(),
                ideal = false,
                idealSectorOrigin = new string[0],
            };

            CompleteEligibility(metadata);
            return metadata;
        }

        private void CompleteEligibility(TelemetryLapMetadata metadata)
        {
            var now = file.CompletedAt;
            metadata.lapId = file.LapId;
            metadata.csvSha256 = file.CsvSha256;
            metadata.csvBytes = file.CsvBytes;
            metadata.recordedLocalDate = now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            metadata.utcOffsetMinutes = (int)now.Offset.TotalMinutes;
            metadata.autopilotUsed = eligibility.AutopilotUsed;
            metadata.officialSetupOnly = eligibility.OfficialSetupOnly;
            metadata.permittedSetupOnly = eligibility.PermittedSetupOnly;
            metadata.setupSnapshot = appliedSetup;
            metadata.appliedSetupFingerprint = appliedSetupHash;
            metadata.eligible = eligibility.Qualifies(metadata.completed, metadata.valid, metadata.ideal,
                session?.competition != null && session.HasContentVersions, metadata.count, metadata.lapTime);
            if (session == null) return;
            metadata.collisionObserved = eligibility.CollisionObserved;
            metadata.collisionVersion = eligibility.CollisionDataAvailable ? 1 : 0;
            metadata.sessionId = session.sessionId;
            metadata.accountUid = session.accountUid;
            metadata.trackId = session.trackId;
            metadata.releaseId = session.releaseId;
            metadata.competitionId = session.competition?.id;
            metadata.setupFingerprint = session.competition?.setupFingerprint;
            metadata.contentVersions = session.contentVersions;
        }

        private void Log(string str)
        {
            if (!log)
                return;

            Debug.Log(str);
        }

        private void SaveOnAbruptExit()
        {
            if (file.IsRecordingReady)
            {
                Save(false, lapTimer.currentLapTime, CreateUnfinishLapMetadata);
            }

            if (session == null && telemetryLapMetadatas.Count > 1)
            {
                IdealTelemetryLapCreator.CreateSyntheticTelemetryLap(telemetryLapMetadatas);
            }
        }
    }
}
