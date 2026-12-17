using UnityEngine;

/// <summary>Display-only estimator in world space. Distances are metres, times seconds, angles radians.</summary>
public sealed class ScopePoseFilter
{
    public enum Mode { Raw, OneEuro, Kalman }
    public const float MaxLeadSeconds = .008f;
    public const float MaxLeadMetres = .002f;
    public const float MaxLeadDegrees = .6f;
    const float RecoveryTime = .080f;
    const float MaxGap = .100f;

    // One identical constant-velocity covariance per Cartesian component. For
    // orientation the innovation lives in the world-space tangent at the prediction.
    struct Covariance
    {
        float p, cross, speed;
        public void Start(float noise)
        {
            p = noise * noise;
            cross = 0;
            speed = p * 1500;
        }

        public void Gain(float dt, float noise, float acceleration, out float k, out float kv)
        {
            float q = acceleration * acceleration;
            float h = .5f * dt * dt;
            float pp = p + 2 * dt * cross + dt * dt * speed + h * h * q;
            float pv = cross + dt * speed + h * dt * q;
            float vv = speed + dt * dt * q;
            float innovation = pp + noise * noise;
            k = pp / innovation;
            kv = pv / innovation;
            p = (1 - k) * pp;
            cross = (1 - k) * pv;
            speed = Mathf.Max(0, vv - kv * pv);
        }
    }

    const float PositionNoise = .0012f, RotationNoise = .005f;
    Covariance positionState, rotationState;
    Vector3 velocity, angular, derivative, spin, recoveryTranslation, recoveryRotation;
    Pose previous, estimate, lastOutput;
    Mode current;
    double lastTime, started, recoveryStart;
    bool initialized, lost;
    public bool Recovering { get; private set; }
    public float AppliedLeadMm { get; private set; }
    public float AppliedLeadDeg { get; private set; }

    public void Reset()
    {
        initialized = lost = Recovering = false;
        AppliedLeadMm = AppliedLeadDeg = 0;
    }

    static Vector3 Log(Quaternion rotation)
    {
        // q and -q must give the same shortest-arc innovation across 180 degrees.
        Vector3 axis = new Vector3(rotation.x,rotation.y,rotation.z);
        if (rotation.w < 0) axis = -axis;
        float n = axis.magnitude;
        return n < 1e-7f ? axis*2 : axis*(2*Mathf.Atan2(n,Mathf.Abs(rotation.w))/n);
    }

    static Quaternion Exp(Vector3 v)
    {
        float n = v.magnitude;
        return n < 1e-7f ? Quaternion.identity : Quaternion.AngleAxis(n*Mathf.Rad2Deg,v/n);
    }

    static float Alpha(float hz, float dt) => 1f / (1f + 1f/(2*Mathf.PI*hz*dt));

    void Start(Pose raw, double time, Mode mode, bool recover)
    {
        recoveryTranslation = recover ? lastOutput.position - raw.position : Vector3.zero;
        recoveryRotation = recover ? Log(lastOutput.rotation * Quaternion.Inverse(raw.rotation)) : Vector3.zero;
        Recovering = recover;
        recoveryStart = started = time;
        previous = estimate = raw;
        velocity = angular = derivative = spin = Vector3.zero;
        positionState.Start(PositionNoise);
        rotationState.Start(RotationNoise);
        current = mode;
        initialized = true;
    }

    public bool Sample(Pose rawTip, bool valid, double time, Mode mode, bool predict, out Pose display)
    {
        display = Pose.identity;
        AppliedLeadMm = AppliedLeadDeg = 0;
        if (!valid || !PhysicalCalibration.ValidPose(rawTip) || double.IsNaN(time) || double.IsInfinity(time))
        {
            lost = true;
            Recovering = false;
            return false; // Never render an extrapolated pose during a dropout.
        }
        if (mode == Mode.Raw)
        {
            Reset();
            display = rawTip;
            return true;
        }
        rawTip.rotation = rawTip.rotation.normalized;
        float dt = (float)(time - lastTime);
        if (initialized && current == mode && !lost && dt == 0)
        {
            display = lastOutput;
            return true;
        }
        bool jump = initialized && (Vector3.Distance(previous.position,rawTip.position) > .06f ||
                                    Quaternion.Angle(previous.rotation,rawTip.rotation) > 30);
        if (!initialized || current != mode || lost || dt < .0001f || dt > MaxGap || jump)
        {
            bool recover = initialized && current == mode && lost && dt > 0 && dt <= .18f &&
                Vector3.Distance(lastOutput.position,rawTip.position) < .008f &&
                Quaternion.Angle(lastOutput.rotation,rawTip.rotation) < 4;
            Start(rawTip,time,mode,recover);
        }
        else
        {
            Vector3 delta = rawTip.position - previous.position;
            Vector3 turn = Log(rawTip.rotation * Quaternion.Inverse(previous.rotation));
            float alpha = Alpha(2.5f,dt);
            derivative = Vector3.Lerp(derivative,delta/dt,alpha);
            spin = Vector3.Lerp(spin,turn/dt,alpha);
            if (mode == Mode.OneEuro)
            {
                float translationHz = Mathf.Min(30,2.2f + 105*derivative.magnitude);
                float rotationHz = Mathf.Min(30,2.2f + 10*spin.magnitude);
                estimate.position = Vector3.Lerp(estimate.position,rawTip.position,Alpha(translationHz,dt));
                estimate.rotation = Quaternion.Slerp(estimate.rotation,rawTip.rotation,Alpha(rotationHz,dt));
                velocity = derivative;
                angular = spin;
            }
            else
            {
                positionState.Gain(dt,PositionNoise,0.55f + Mathf.Min(15,75*Mathf.Max(0,derivative.magnitude-.025f)),out float k,out float kv);
                Vector3 predicted = estimate.position + velocity*dt;
                Vector3 innovation = rawTip.position - predicted;
                estimate.position = predicted + k*innovation;
                velocity += kv*innovation;
                rotationState.Gain(dt,RotationNoise,2.5f + Mathf.Min(70,35*Mathf.Max(0,spin.magnitude-.10f)),out k,out kv);
                Quaternion prior = Exp(angular*dt)*estimate.rotation;
                Vector3 error = Log(rawTip.rotation*Quaternion.Inverse(prior));
                estimate.rotation = (Exp(error*k)*prior).normalized;
                angular += kv*error;
            }
        }
        lost = false;
        lastTime = time;
        previous = rawTip;
        display = estimate;
        if (Recovering)
        {
            float remaining = 1-Mathf.SmoothStep(0,1,(float)(time-recoveryStart)/RecoveryTime);
            display.position += recoveryTranslation*remaining;
            display.rotation = Exp(recoveryRotation*remaining)*display.rotation;
            Recovering = remaining > 0;
        }
        else if (predict && time-started >= RecoveryTime)
        {
            // Only compensate lag along the direction of a current measurement.
            // Clamp each lead to both its cap and the remaining measurement error.
            Vector3 lead = Lead(velocity,rawTip.position-display.position,MaxLeadMetres,.012f);
            Vector3 turn = Lead(angular,Log(rawTip.rotation*Quaternion.Inverse(display.rotation)),
                                MaxLeadDegrees*Mathf.Deg2Rad,.08f);
            display.position += lead;
            display.rotation = Exp(turn)*display.rotation;
            AppliedLeadMm = lead.magnitude*1000;
            AppliedLeadDeg = turn.magnitude*Mathf.Rad2Deg;
        }
        if (!PhysicalCalibration.ValidPose(display)) { Reset(); return false; }
        lastOutput = display;
        return true;
    }

    static Vector3 Lead(Vector3 speed, Vector3 residual, float cap, float deadband)
    {
        float magnitude = speed.magnitude;
        if (magnitude <= deadband) return Vector3.zero;
        Vector3 direction = speed/magnitude;
        return direction*Mathf.Max(0,Mathf.Min(Mathf.Min(magnitude*MaxLeadSeconds,cap),Vector3.Dot(direction,residual)));
    }

    // Reconstruct the display grip from the smoothed distal tip. The fixed
    // grip-to-tip lever arm is preserved, even during pure rotation.
    public static Pose GripForTip(Pose tip, Pose gripToTip)
    {
        Quaternion r = (tip.rotation * Quaternion.Inverse(gripToTip.rotation)).normalized;
        return new Pose(tip.position - r*gripToTip.position,r);
    }
}
