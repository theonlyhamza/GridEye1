using GridEye.Core.Enums;
using GridEye.Core.Models;
using GridEye.Core.Seats;

namespace GridEye.Core.Algorithms;

/// <summary>
/// Configuration thresholds for the time-based hysteresis seat state machine.
/// </summary>
public sealed class OccupancyEngineOptions
{
    public TimeSpan OccupiedConfirmDuration { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan FreeConfirmDuration { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan ItemsLeftBehindConfirmDuration { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan LowConfidenceConfirmDuration { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan CameraLostTimeout { get; init; } = TimeSpan.FromSeconds(15);
    /// <summary>How long contradicting frames are tolerated before a pending transition is abandoned.</summary>
    public TimeSpan MissGraceDuration { get; init; } = TimeSpan.FromSeconds(2.5);
    public double MinPersonConfidence { get; init; } = 0.40;
    public double MinBagConfidence { get; init; } = 0.35;
    public double MinSeatOverlapRatio { get; init; } = 0.15;
}

/// <summary>
/// Outcome produced by processing a frame observation or evaluating camera timeouts.
/// </summary>
public sealed class OccupancyEvaluationResult
{
    public IReadOnlyList<OccupancyEvent> Transitions { get; init; } = Array.Empty<OccupancyEvent>();
    public IReadOnlyList<Alert> RaisedAlerts { get; init; } = Array.Empty<Alert>();
    public SeatCounts Counts { get; init; }
    public bool IgnoredAsStale { get; init; }
}

/// <summary>
/// Time-based hysteresis state machine deciding each seat's state
/// (<see cref="SeatStatus.Free"/>, <see cref="SeatStatus.Occupied"/>,
/// <see cref="SeatStatus.ItemsLeftBehind"/>, <see cref="SeatStatus.Unknown"/>)
/// without single-frame flickering.
/// </summary>
public sealed class OccupancyEngine
{
    private static readonly HashSet<string> SupportedBagClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "backpack",
        "handbag",
        "suitcase"
    };

    private sealed class SeatHysteresisState
    {
        public SeatStatus? PendingTargetStatus { get; set; }
        public DateTimeOffset? PendingSinceUtc { get; set; }
        public string? PendingBagClass { get; set; }
        public double? PendingConfidence { get; set; }
        public DateTimeOffset? LastSupportedUtc { get; set; }
    }

    private sealed class CameraStreamState
    {
        public DateTimeOffset LastValidTimestampUtc { get; set; }
        public long LastFrameNumber { get; set; } = -1;
        public bool HasFrame { get; set; }
    }

    private sealed record SeatFrameEvidence(
        bool HasValidPerson,
        double? MaxPersonConfidence,
        bool HasValidBag,
        string? TopBagClass,
        double? MaxBagConfidence,
        bool HasOnlyLowConfidenceEvidence);

    private readonly SeatManager _seatManager;
    private readonly OccupancyEngineOptions _options;
    private readonly Dictionary<string, SeatHysteresisState> _seatStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CameraStreamState> _cameraStreams = new(StringComparer.OrdinalIgnoreCase);

    public OccupancyEngine(SeatManager seatManager, OccupancyEngineOptions? options = null)
    {
        _seatManager = seatManager ?? throw new ArgumentNullException(nameof(seatManager));
        _options = options ?? new OccupancyEngineOptions();
        ValidateOptions(_options);
    }

    /// <summary>
    /// Evaluates one frame observation for a camera and commits confirmed transitions after hysteresis durations elapse.
    /// </summary>
    public OccupancyEvaluationResult ProcessObservation(FrameObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        if (string.IsNullOrWhiteSpace(observation.CameraId))
            throw new ArgumentException("CameraId is required.", nameof(observation));

        // Reject stale or out-of-order frames so old payloads cannot corrupt state timers.
        if (_cameraStreams.TryGetValue(observation.CameraId, out var streamState) && streamState.HasFrame)
        {
            if (observation.TimestampUtc < streamState.LastValidTimestampUtc ||
                (observation.TimestampUtc == streamState.LastValidTimestampUtc && observation.FrameNumber <= streamState.LastFrameNumber))
            {
                return new OccupancyEvaluationResult
                {
                    Counts = _seatManager.GetCounts(),
                    IgnoredAsStale = true
                };
            }
        }
        else if (streamState is null)
        {
            streamState = new CameraStreamState();
            _cameraStreams[observation.CameraId] = streamState;
        }

        streamState.LastValidTimestampUtc = observation.TimestampUtc;
        streamState.LastFrameNumber = observation.FrameNumber;
        streamState.HasFrame = true;

        var cameraSeats = _seatManager.GetSeatsByCamera(observation.CameraId);
        if (cameraSeats.Count == 0)
        {
            return new OccupancyEvaluationResult { Counts = _seatManager.GetCounts() };
        }

        var evidenceBySeat = BuildEvidenceBySeat(observation, cameraSeats);
        var transitions = new List<OccupancyEvent>();
        var alerts = new List<Alert>();

        foreach (var seat in cameraSeats)
        {
            if (!seat.IsActive) continue;

            var tracker = GetOrCreateTracker(seat.SeatId);
            var evidence = evidenceBySeat[seat.SeatId];
            var currentStatus = seat.CurrentStatus;
            var desiredStatus = ResolveDesiredStatus(currentStatus, evidence);

            // A short run of contradicting frames (missed or spurious detection) does not restart the timer.
            if (tracker.PendingTargetStatus is not null &&
                desiredStatus != tracker.PendingTargetStatus &&
                observation.TimestampUtc - tracker.LastSupportedUtc!.Value <= _options.MissGraceDuration)
            {
                _seatManager.UpdateStatus(seat.SeatId, currentStatus, observation.TimestampUtc);
                continue;
            }

            if (desiredStatus == currentStatus)
            {
                // Evidence agrees with current state: reset pending hysteresis timer so transient noise cannot accumulate.
                ResetPending(tracker);
                _seatManager.UpdateStatus(seat.SeatId, currentStatus, observation.TimestampUtc);
                continue;
            }

            if (tracker.PendingTargetStatus != desiredStatus)
            {
                tracker.PendingTargetStatus = desiredStatus;
                tracker.PendingSinceUtc = observation.TimestampUtc;
                tracker.LastSupportedUtc = observation.TimestampUtc;
                tracker.PendingBagClass = evidence.TopBagClass;
                tracker.PendingConfidence = SelectConfidence(desiredStatus, evidence);
                continue;
            }

            tracker.LastSupportedUtc = observation.TimestampUtc;
            if (evidence.TopBagClass is not null)
                tracker.PendingBagClass = evidence.TopBagClass;

            var candidateConfidence = SelectConfidence(desiredStatus, evidence);
            if (candidateConfidence.HasValue)
                tracker.PendingConfidence = candidateConfidence;

            var elapsed = observation.TimestampUtc - tracker.PendingSinceUtc!.Value;
            var requiredDuration = GetRequiredConfirmationDuration(currentStatus, desiredStatus);

            if (elapsed >= requiredDuration)
            {
                var evt = CommitTransition(
                    seat,
                    currentStatus,
                    desiredStatus,
                    observation.TimestampUtc,
                    observation.FrameNumber,
                    tracker.PendingConfidence,
                    BuildTransitionReason(currentStatus, desiredStatus, requiredDuration, tracker.PendingBagClass));

                transitions.Add(evt);

                if (desiredStatus == SeatStatus.ItemsLeftBehind)
                {
                    alerts.Add(CreateUnattendedItemAlert(
                        seat,
                        observation.TimestampUtc,
                        tracker.PendingBagClass,
                        tracker.PendingConfidence));
                }

                ResetPending(tracker);
            }
        }

        return new OccupancyEvaluationResult
        {
            Transitions = transitions,
            RaisedAlerts = alerts,
            Counts = _seatManager.GetCounts()
        };
    }

    /// <summary>
    /// Transitions seats to <see cref="SeatStatus.Unknown"/> if their camera has stopped sending
    /// valid observations for longer than <see cref="OccupancyEngineOptions.CameraLostTimeout"/>.
    /// </summary>
    public TimeSpan CameraLostTimeout => _options.CameraLostTimeout;

    /// <summary>
    /// Starts the lost-camera clock for a camera that has not sent a frame since startup,
    /// so that statuses restored from the database cannot stay stale forever.
    /// </summary>
    public void TrackCamera(string cameraId, DateTimeOffset nowUtc)
    {
        if (!_cameraStreams.ContainsKey(cameraId))
            _cameraStreams[cameraId] = new CameraStreamState { LastValidTimestampUtc = nowUtc };
    }

    /// <summary>
    /// Captures the state for one camera (or all cameras) and returns an action that restores it.
    /// Used to roll back when persisting the results fails.
    /// </summary>
    public Action CreateCheckpoint(string? cameraId = null)
    {
        var cameraIds = cameraId is null ? _cameraStreams.Keys.ToList() : new List<string> { cameraId };
        var streams = cameraIds.Select(id => (Id: id, State: _cameraStreams.TryGetValue(id, out var s)
            ? new CameraStreamState { LastValidTimestampUtc = s.LastValidTimestampUtc, LastFrameNumber = s.LastFrameNumber, HasFrame = s.HasFrame }
            : null)).ToList();

        var seats = cameraIds.SelectMany(_seatManager.GetSeatsByCamera).Select(seat =>
        {
            var t = GetOrCreateTracker(seat.SeatId);
            return (seat, seat.CurrentStatus, seat.StatusChangedAtUtc, seat.LastUpdatedUtc,
                t.PendingTargetStatus, t.PendingSinceUtc, t.PendingBagClass, t.PendingConfidence, t.LastSupportedUtc);
        }).ToList();

        return () =>
        {
            foreach (var (id, state) in streams)
            {
                if (state is null) _cameraStreams.Remove(id);
                else _cameraStreams[id] = state;
            }

            foreach (var s in seats)
            {
                _seatManager.UpdateStatus(s.seat.SeatId, s.CurrentStatus, s.LastUpdatedUtc);
                s.seat.StatusChangedAtUtc = s.StatusChangedAtUtc;
                var t = GetOrCreateTracker(s.seat.SeatId);
                t.PendingTargetStatus = s.PendingTargetStatus;
                t.PendingSinceUtc = s.PendingSinceUtc;
                t.PendingBagClass = s.PendingBagClass;
                t.PendingConfidence = s.PendingConfidence;
                t.LastSupportedUtc = s.LastSupportedUtc;
            }
        };
    }

    public OccupancyEvaluationResult EvaluateCameraTimeouts(DateTimeOffset currentUtc)
    {
        var transitions = new List<OccupancyEvent>();

        foreach (var (cameraId, streamState) in _cameraStreams)
        {
            if (currentUtc - streamState.LastValidTimestampUtc <= _options.CameraLostTimeout)
                continue;

            var cameraSeats = _seatManager.GetSeatsByCamera(cameraId);
            foreach (var seat in cameraSeats)
            {
                if (!seat.IsActive)
                    continue;

                var tracker = GetOrCreateTracker(seat.SeatId);
                ResetPending(tracker);
                if (seat.CurrentStatus == SeatStatus.Unknown)
                    continue;

                var evt = CommitTransition(
                    seat,
                    seat.CurrentStatus,
                    SeatStatus.Unknown,
                    currentUtc,
                    streamState.LastFrameNumber >= 0 ? streamState.LastFrameNumber : null,
                    null,
                    $"Camera {cameraId} exceeded lost timeout ({_options.CameraLostTimeout.TotalSeconds:0}s).");

                transitions.Add(evt);
            }
        }

        return new OccupancyEvaluationResult
        {
            Transitions = transitions,
            Counts = _seatManager.GetCounts()
        };
    }

    private Dictionary<string, SeatFrameEvidence> BuildEvidenceBySeat(
        FrameObservation observation,
        IReadOnlyList<Seat> cameraSeats)
    {
        var validPeople = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var validBags = new Dictionary<string, (string ClassName, double Confidence)>(StringComparer.OrdinalIgnoreCase);
        var lowConfidenceSeats = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var person in observation.People)
        {
            var matchedSeatId = ResolveSeatId(person.SeatId, person.BoundingBox, cameraSeats, useLowerBody: true);
            if (matchedSeatId is null) continue;

            if (person.Confidence >= _options.MinPersonConfidence)
            {
                if (!validPeople.TryGetValue(matchedSeatId, out var existing) || person.Confidence > existing)
                    validPeople[matchedSeatId] = person.Confidence;
            }
            else
            {
                lowConfidenceSeats.Add(matchedSeatId);
            }
        }

        foreach (var obj in observation.Objects)
        {
            if (!SupportedBagClasses.Contains(obj.ClassName))
                continue;

            var matchedSeatId = ResolveSeatId(obj.SeatId, obj.BoundingBox, cameraSeats, useLowerBody: false);
            if (matchedSeatId is null) continue;

            if (obj.Confidence >= _options.MinBagConfidence)
            {
                if (!validBags.TryGetValue(matchedSeatId, out var existing) || obj.Confidence > existing.Confidence)
                    validBags[matchedSeatId] = (obj.ClassName.ToLowerInvariant(), obj.Confidence);
            }
            else
            {
                lowConfidenceSeats.Add(matchedSeatId);
            }
        }

        var result = new Dictionary<string, SeatFrameEvidence>(StringComparer.OrdinalIgnoreCase);
        foreach (var seat in cameraSeats)
        {
            bool hasPerson = validPeople.TryGetValue(seat.SeatId, out var personConf);
            bool hasBag = validBags.TryGetValue(seat.SeatId, out var bagInfo);
            bool hasOnlyLowConf = !hasPerson && !hasBag && lowConfidenceSeats.Contains(seat.SeatId);

            result[seat.SeatId] = new SeatFrameEvidence(
                hasPerson,
                hasPerson ? personConf : null,
                hasBag,
                hasBag ? bagInfo.ClassName : null,
                hasBag ? bagInfo.Confidence : null,
                hasOnlyLowConf);
        }

        return result;
    }

    private string? ResolveSeatId(
        string? explicitSeatId,
        BoundingBox? detectionBox,
        IReadOnlyList<Seat> cameraSeats,
        bool useLowerBody)
    {
        if (!string.IsNullOrWhiteSpace(explicitSeatId))
        {
            return cameraSeats.Any(s => string.Equals(s.SeatId, explicitSeatId, StringComparison.OrdinalIgnoreCase))
                ? explicitSeatId
                : null;
        }

        if (detectionBox is null)
            return null;

        var probeBox = useLowerBody ? detectionBox.GetLowerBodyRegion() : detectionBox;
        string? bestSeatId = null;
        double bestOverlap = _options.MinSeatOverlapRatio;

        foreach (var seat in cameraSeats)
        {
            var seatBounds = seat.GetBoundsOrDefault();
            if (seatBounds is null) continue;

            double overlap = probeBox.OverlapRatioOver(seatBounds);
            if (overlap >= bestOverlap)
            {
                bestOverlap = overlap;
                bestSeatId = seat.SeatId;
            }
        }

        return bestSeatId;
    }

    private static SeatStatus ResolveDesiredStatus(SeatStatus currentStatus, SeatFrameEvidence evidence)
    {
        if (evidence.HasValidPerson)
            return SeatStatus.Occupied;

        if (evidence.HasOnlyLowConfidenceEvidence)
            return SeatStatus.Unknown;

        if (evidence.HasValidBag)
        {
            // A bag with nobody there is unattended, whatever the seat showed before.
            return SeatStatus.ItemsLeftBehind;
        }

        return SeatStatus.Free;
    }

    private TimeSpan GetRequiredConfirmationDuration(SeatStatus currentStatus, SeatStatus desiredStatus)
    {
        if (desiredStatus == SeatStatus.Unknown)
            return _options.LowConfidenceConfirmDuration;

        if (desiredStatus == SeatStatus.Occupied)
            return _options.OccupiedConfirmDuration;

        if (desiredStatus == SeatStatus.ItemsLeftBehind)
            return _options.ItemsLeftBehindConfirmDuration;

        // Transitioning to Free
        return _options.FreeConfirmDuration;
    }

    private OccupancyEvent CommitTransition(
        Seat seat,
        SeatStatus previousStatus,
        SeatStatus newStatus,
        DateTimeOffset timestampUtc,
        long? frameNumber,
        double? confidence,
        string reason)
    {
        _seatManager.UpdateStatus(seat.SeatId, newStatus, timestampUtc);

        return new OccupancyEvent
        {
            SeatId = seat.SeatId,
            CameraId = seat.CameraId,
            PreviousStatus = previousStatus,
            NewStatus = newStatus,
            Confidence = confidence,
            FrameNumber = frameNumber,
            Reason = reason,
            RecordedAtUtc = timestampUtc
        };
    }

    private static Alert CreateUnattendedItemAlert(
        Seat seat,
        DateTimeOffset timestampUtc,
        string? bagClass,
        double? confidence)
    {
        var itemName = string.IsNullOrWhiteSpace(bagClass) ? "item" : bagClass;
        return new Alert
        {
            SeatId = seat.SeatId,
            CameraId = seat.CameraId,
            AlertType = AlertType.PossibleUnattendedItem,
            Severity = AlertSeverity.High,
            Status = AlertStatus.Open,
            DetectedItemClass = bagClass,
            Confidence = confidence,
            Description = $"Possible unattended {itemName} detected at {seat.Label} ({seat.SeatId}); requires staff verification.",
            RecordedAtUtc = timestampUtc
        };
    }

    private static double? SelectConfidence(SeatStatus desiredStatus, SeatFrameEvidence evidence) =>
        desiredStatus switch
        {
            SeatStatus.Occupied => evidence.MaxPersonConfidence,
            SeatStatus.ItemsLeftBehind => evidence.MaxBagConfidence,
            _ => null
        };

    private static string BuildTransitionReason(
        SeatStatus from,
        SeatStatus to,
        TimeSpan duration,
        string? bagClass) =>
        to switch
        {
            SeatStatus.Occupied => $"Person confirmed on seat for {duration.TotalSeconds:0.#}s ({from} -> {to}).",
            SeatStatus.Free => $"No person or bag detected for {duration.TotalSeconds:0.#}s ({from} -> {to}).",
            SeatStatus.ItemsLeftBehind => $"Unattended {(bagClass ?? "bag")} with no person for {duration.TotalSeconds:0.#}s.",
            SeatStatus.Unknown => $"Sustained low-confidence detections for {duration.TotalSeconds:0.#}s.",
            _ => $"State changed from {from} to {to}."
        };

    private SeatHysteresisState GetOrCreateTracker(string seatId)
    {
        if (!_seatStates.TryGetValue(seatId, out var tracker))
        {
            tracker = new SeatHysteresisState();
            _seatStates[seatId] = tracker;
        }
        return tracker;
    }

    private static void ResetPending(SeatHysteresisState tracker)
    {
        tracker.PendingTargetStatus = null;
        tracker.PendingSinceUtc = null;
        tracker.PendingBagClass = null;
        tracker.PendingConfidence = null;
        tracker.LastSupportedUtc = null;
    }

    private static void ValidateOptions(OccupancyEngineOptions options)
    {
        if (options.OccupiedConfirmDuration < TimeSpan.Zero ||
            options.FreeConfirmDuration < TimeSpan.Zero ||
            options.ItemsLeftBehindConfirmDuration < TimeSpan.Zero ||
            options.LowConfidenceConfirmDuration < TimeSpan.Zero ||
            options.CameraLostTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Confirmation durations cannot be negative and CameraLostTimeout must be positive.");
        }

        if (options.MinPersonConfidence is < 0 or > 1 ||
            options.MinBagConfidence is < 0 or > 1 ||
            options.MinSeatOverlapRatio is <= 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Confidence and overlap thresholds must be valid ratios.");
        }
    }
}
