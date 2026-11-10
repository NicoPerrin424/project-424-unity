namespace Perrinn424
{
// Receives driver inputs before the controller adds its automatic brake hold.
public sealed class Perrinn424PedalGearToggle
{
    const float ThrottleReleased = 0.01f;
    const float ThrottlePressed = 0.1f;
    const float StationarySpeed = 0.1f; // m/s, in either direction

    enum Gesture { Idle, Armed, Pressed }
    Gesture gesture;
    int armedDirection;
    bool requireThrottleRelease;

    public void Reset()
    {
        gesture = Gesture.Idle;
        requireThrottleRelease = false;
    }

    // Returns true while propulsion must be suppressed, including after cancellation.
    public bool Update(float throttle, bool driverBraking, float speed, ref int direction)
    {
        if (requireThrottleRelease)
        {
            requireThrottleRelease = throttle > ThrottleReleased;
            return true;
        }

        bool eligible = driverBraking && System.Math.Abs(speed) <= StationarySpeed
            && (direction == 1 || direction == -1);
        if (!eligible || (gesture != Gesture.Idle && direction != armedDirection))
        {
            bool cancelled = gesture == Gesture.Pressed;
            gesture = Gesture.Idle;
            requireThrottleRelease = cancelled && throttle > ThrottleReleased;
            return cancelled;
        }

        if (gesture == Gesture.Idle && throttle <= ThrottleReleased)
        {
            gesture = Gesture.Armed;
            armedDirection = direction;
        }
        else if (gesture == Gesture.Armed && throttle >= ThrottlePressed)
            gesture = Gesture.Pressed;
        else if (gesture == Gesture.Pressed && throttle <= ThrottleReleased)
        {
            direction = -direction;
            armedDirection = direction;
            gesture = Gesture.Armed;
            return true;
        }

        return gesture == Gesture.Pressed;
    }
}
}
