using PowerLauncher.PluginSDK.Hotkeys;

namespace PowerLauncher.Interop.Input;

/// <summary>
/// Recognizes 3- and 4-finger swipe and tap gestures from sequences of Precision Touchpad contact frames.
/// </summary>
public sealed class TouchpadGestureRecognizer
{
    public const double HorizontalSwipeThresholdMm = 12.0;
    public const double VerticalSwipeThresholdMm = 10.0;
    public const double AxisDominanceRatio = 1.5;
    public const double MinFingerCoherenceRatio = 0.35;
    public const long ThreeFingerSwipeSettleMs = 55;
    public const long FourFingerSwipeSettleMs = 15;
    public const long MaxTapDurationMs = 280;
    public const double MaxTapMovementMm = 3.5;
    public const long MaxPreGestureDurationMs = 180;
    public const double MaxPreGestureMovementMm = 6.0;
    public const long StaleSessionTimeoutMs = 500;

    private const double MaxTapMovementSqMm = MaxTapMovementMm * MaxTapMovementMm;
    private const double MaxPreGestureMovementSqMm = MaxPreGestureMovementMm * MaxPreGestureMovementMm;
    private const int MaxTrackedContacts = 10;

    private struct TrackedContact
    {
        public uint ContactId;
        public double FirstXMm;
        public double FirstYMm;
        public double AnchorXMm;
        public double AnchorYMm;
        public double LastXMm;
        public double LastYMm;
        public bool SeenThisFrame;
    }

    private readonly TrackedContact[] _tracked = new TrackedContact[MaxTrackedContacts];
    private int _trackedCount;

    private bool _inSession;
    private long _sessionStartMs;
    private long _lastFrameMs;
    private bool _sessionInvalidated;
    private bool _gestureFired;
    private bool _fingersLifting;
    private int _maxFingerCount;
    private int _gestureFingerCount;
    private long _gestureAnchorMs;
    private double _maxSingleFingerTravelSqMm;
    private TouchpadGesture? _pendingLiftSwipe;

    /// <summary>
    /// Resets all in-progress touch session state.
    /// </summary>
    public void Reset()
    {
        _trackedCount = 0;
        _inSession = false;
        _sessionStartMs = 0;
        _lastFrameMs = 0;
        _sessionInvalidated = false;
        _gestureFired = false;
        _fingersLifting = false;
        _maxFingerCount = 0;
        _gestureFingerCount = 0;
        _gestureAnchorMs = 0;
        _maxSingleFingerTravelSqMm = 0;
        _pendingLiftSwipe = null;
    }

    /// <summary>
    /// Processes one logical touchpad contact frame and returns a recognized <see cref="TouchpadGesture"/>
    /// if a gesture triggered on this frame.
    /// </summary>
    public TouchpadGesture? ProcessFrame(ReadOnlySpan<TouchpadContact> contacts, long timestampMs)
    {
        if (_inSession && timestampMs - _lastFrameMs > StaleSessionTimeoutMs)
            Reset();

        for (int i = 0; i < _trackedCount; i++)
            _tracked[i].SeenThisFrame = false;

        int activeCount = 0;
        bool trackedContactLostConfidence = false;

        foreach (ref readonly TouchpadContact contact in contacts)
        {
            if (!contact.IsDown)
                continue;

            int existingIndex = FindTrackedIndex(contact.ContactId);
            if (!contact.IsConfident)
            {
                if (existingIndex >= 0)
                    trackedContactLostConfidence = true;
                continue;
            }

            if (existingIndex >= 0)
            {
                if (_tracked[existingIndex].SeenThisFrame)
                    continue; // Duplicate contact ID within same frame

                _tracked[existingIndex].SeenThisFrame = true;
                _tracked[existingIndex].LastXMm = contact.XMm;
                _tracked[existingIndex].LastYMm = contact.YMm;

                double travelSq = DistanceSquared(
                    _tracked[existingIndex].FirstXMm,
                    _tracked[existingIndex].FirstYMm,
                    contact.XMm,
                    contact.YMm);
                if (travelSq > _maxSingleFingerTravelSqMm)
                    _maxSingleFingerTravelSqMm = travelSq;

                activeCount++;
            }
            else
            {
                if (_trackedCount < MaxTrackedContacts)
                {
                    _tracked[_trackedCount++] = new TrackedContact
                    {
                        ContactId = contact.ContactId,
                        FirstXMm = contact.XMm,
                        FirstYMm = contact.YMm,
                        AnchorXMm = contact.XMm,
                        AnchorYMm = contact.YMm,
                        LastXMm = contact.XMm,
                        LastYMm = contact.YMm,
                        SeenThisFrame = true
                    };
                }

                activeCount++;
            }
        }

        // Remove lifted or non-confident contacts
        int writeIdx = 0;
        for (int i = 0; i < _trackedCount; i++)
        {
            if (_tracked[i].SeenThisFrame)
                _tracked[writeIdx++] = _tracked[i];
        }
        _trackedCount = writeIdx;

        if (trackedContactLostConfidence)
        {
            _sessionInvalidated = true;
            _pendingLiftSwipe = null;
        }

        if (activeCount == 0)
        {
            TouchpadGesture? completedGesture = null;

            if (_inSession && !_gestureFired && !_sessionInvalidated)
            {
                if (_pendingLiftSwipe is { } pendingSwipe)
                {
                    completedGesture = pendingSwipe;
                }
                else if (_maxFingerCount is 3 or 4
                    && timestampMs - _sessionStartMs <= MaxTapDurationMs
                    && _maxSingleFingerTravelSqMm <= MaxTapMovementSqMm)
                {
                    completedGesture = _maxFingerCount == 3
                        ? TouchpadGesture.ThreeFingerTap
                        : TouchpadGesture.FourFingerTap;
                }
            }

            Reset();
            return completedGesture;
        }

        if (!_inSession)
        {
            _inSession = true;
            _sessionStartMs = timestampMs;
        }

        _lastFrameMs = timestampMs;

        if (_gestureFired || _sessionInvalidated)
            return null;

        if (activeCount >= 5)
        {
            _sessionInvalidated = true;
            _pendingLiftSwipe = null;
            return null;
        }

        if (activeCount > _maxFingerCount)
        {
            if (!_fingersLifting)
            {
                if (activeCount is 3 or 4)
                {
                    if (_maxFingerCount > 0
                        && (timestampMs - _sessionStartMs > MaxPreGestureDurationMs
                            || _maxSingleFingerTravelSqMm > MaxPreGestureMovementSqMm))
                    {
                        _sessionInvalidated = true;
                        _pendingLiftSwipe = null;
                        return null;
                    }

                    _gestureFingerCount = activeCount;
                    _gestureAnchorMs = timestampMs;
                    _pendingLiftSwipe = null;
                    ReanchorTrackedContacts();
                }

                _maxFingerCount = activeCount;
            }
        }
        else if (activeCount < _maxFingerCount)
        {
            _fingersLifting = true;
            if (_pendingLiftSwipe is { } pendingSwipe)
            {
                _gestureFired = true;
                _pendingLiftSwipe = null;
                return pendingSwipe;
            }

            return null;
        }

        if (!_fingersLifting
            && _gestureFingerCount is 3 or 4
            && activeCount == _gestureFingerCount
            && _trackedCount == _gestureFingerCount)
        {
            TouchpadGesture? candidate = TryEvaluateSwipe(_gestureFingerCount);
            if (candidate is { } swipe)
            {
                long settleMs = _gestureFingerCount == 3
                    ? ThreeFingerSwipeSettleMs
                    : FourFingerSwipeSettleMs;

                if (timestampMs - _gestureAnchorMs >= settleMs)
                {
                    _gestureFired = true;
                    _pendingLiftSwipe = null;
                    return swipe;
                }

                _pendingLiftSwipe = swipe;
            }
        }

        return null;
    }

    private TouchpadGesture? TryEvaluateSwipe(int fingerCount)
    {
        double sumDx = 0;
        double sumDy = 0;

        for (int i = 0; i < _trackedCount; i++)
        {
            sumDx += _tracked[i].LastXMm - _tracked[i].AnchorXMm;
            sumDy += _tracked[i].LastYMm - _tracked[i].AnchorYMm;
        }

        double avgDx = sumDx / _trackedCount;
        double avgDy = sumDy / _trackedCount;
        double absDx = Math.Abs(avgDx);
        double absDy = Math.Abs(avgDy);

        if (absDx >= HorizontalSwipeThresholdMm && absDx >= absDy * AxisDominanceRatio)
        {
            bool right = avgDx > 0;
            double minPerFinger = HorizontalSwipeThresholdMm * MinFingerCoherenceRatio;
            for (int i = 0; i < _trackedCount; i++)
            {
                double dx = _tracked[i].LastXMm - _tracked[i].AnchorXMm;
                if (right ? dx < minPerFinger : -dx < minPerFinger)
                    return null;
            }

            return (fingerCount, right) switch
            {
                (3, true) => TouchpadGesture.ThreeFingerSwipeRight,
                (3, false) => TouchpadGesture.ThreeFingerSwipeLeft,
                (4, true) => TouchpadGesture.FourFingerSwipeRight,
                (4, false) => TouchpadGesture.FourFingerSwipeLeft,
                _ => null
            };
        }

        if (absDy >= VerticalSwipeThresholdMm && absDy >= absDx * AxisDominanceRatio)
        {
            bool down = avgDy > 0;
            double minPerFinger = VerticalSwipeThresholdMm * MinFingerCoherenceRatio;
            for (int i = 0; i < _trackedCount; i++)
            {
                double dy = _tracked[i].LastYMm - _tracked[i].AnchorYMm;
                if (down ? dy < minPerFinger : -dy < minPerFinger)
                    return null;
            }

            return (fingerCount, down) switch
            {
                (3, false) => TouchpadGesture.ThreeFingerSwipeUp,
                (3, true) => TouchpadGesture.ThreeFingerSwipeDown,
                (4, false) => TouchpadGesture.FourFingerSwipeUp,
                (4, true) => TouchpadGesture.FourFingerSwipeDown,
                _ => null
            };
        }

        return null;
    }

    private void ReanchorTrackedContacts()
    {
        for (int i = 0; i < _trackedCount; i++)
        {
            _tracked[i].AnchorXMm = _tracked[i].LastXMm;
            _tracked[i].AnchorYMm = _tracked[i].LastYMm;
        }
    }

    private int FindTrackedIndex(uint contactId)
    {
        for (int i = 0; i < _trackedCount; i++)
        {
            if (_tracked[i].ContactId == contactId)
                return i;
        }

        return -1;
    }

    private static double DistanceSquared(double x1, double y1, double x2, double y2)
    {
        double dx = x2 - x1;
        double dy = y2 - y1;
        return dx * dx + dy * dy;
    }
}
