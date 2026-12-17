using System;
using UnityEditor;
using UnityEngine;
using Mode = ScopePoseFilter.Mode;

public static class ScopePoseFilterValidation
{
    static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Scope filter: " + message);
    }

    [MenuItem("Endoscope/Validate controller filters")]
    public static void Run()
    {
        foreach (Mode mode in new[] { Mode.OneEuro, Mode.Kalman })
        {
            foreach (int hz in new[] { 72, 90, 120 }) TestSignal(mode,hz);
            TestRecovery(mode);
            TestPivot(mode);
        }
        Debug.Log("Controller filter checks passed.");
    }

    static float Degrees(Quaternion a, Quaternion b)
    {
        Quaternion q = a * Quaternion.Inverse(b);
        return 2*Mathf.Rad2Deg*Mathf.Atan2(new Vector3(q.x,q.y,q.z).magnitude,Mathf.Abs(q.w));
    }

    static void TestSignal(Mode mode,int hz)
    {
        var basic = new ScopePoseFilter();
        var lead = new ScopePoseFilter();
        var raw = new ScopePoseFilter();
        var mount = new Pose(new Vector3(.03f,0,.18f),Quaternion.Euler(0,10,0));
        Pose truth = PhysicalCalibration.Compose(Pose.identity,mount);
        float before = 0, after = 0, angleBefore = 0, angleAfter = 0;
        float lag = 0, compensated = 0;
        int rampSamples = 0;
        for (int i=0; i<hz*3; i++)
        {
            double t=i/(double)hz;
            float s=(float)t;
            if (s<1)
            {
                var grip=new Pose(new Vector3(.001f*Mathf.Sin(91*s),.0007f*Mathf.Cos(143*s),0),
                    Quaternion.Euler(.3f*Mathf.Sin(107*s),.45f*Mathf.Cos(83*s),0));
                Pose measured=PhysicalCalibration.Compose(grip,mount);
                if ((i&1)==1)
                {
                    Quaternion q=measured.rotation;
                    measured.rotation=new Quaternion(-q.x,-q.y,-q.z,-q.w);
                }
                Require(basic.Sample(measured,true,t,mode,false,out Pose filtered),"valid input rejected");
                lead.Sample(measured,true,t,mode,true,out _);
                raw.Sample(measured,true,t,Mode.Raw,true,out Pose identical);
                Require(identical.position.Equals(measured.position) && identical.rotation.Equals(measured.rotation),"raw bypass");
                var recomposed=PhysicalCalibration.Compose(ScopePoseFilter.GripForTip(filtered,mount),mount);
                Require(Vector3.Distance(filtered.position,recomposed.position)<.000002f &&
                    Degrees(filtered.rotation,recomposed.rotation)<.1f,"broken rigid mount");
                if (s<.25f) continue;
                before+=(truth.position-measured.position).sqrMagnitude;
                after+=(truth.position-filtered.position).sqrMagnitude;
                angleBefore+=Degrees(truth.rotation,measured.rotation);
                angleAfter+=Degrees(truth.rotation,filtered.rotation);
            }
            else
            {
                float displacement=Mathf.Min(s-1,1);
                Pose next=new Pose(truth.position+Vector3.right*.12f*displacement,
                    Quaternion.AngleAxis(60*displacement,Vector3.up)*truth.rotation);
                basic.Sample(next,true,t,mode,false,out Pose filtered);
                lead.Sample(next,true,t,mode,true,out Pose predicted);
                Require(PhysicalCalibration.ValidPose(predicted),"invalid prediction");
                Require(Vector3.Distance(filtered.position,predicted.position)<=.00201f &&
                    Degrees(filtered.rotation,predicted.rotation)<=.61f,"lead limit");
                if (s>1.3f && s<1.95f)
                {
                    rampSamples++;
                    lag+=Vector3.Distance(next.position,filtered.position);
                    compensated+=Vector3.Distance(next.position,predicted.position);
                }
                if (s>2.5f) Require(Vector3.Distance(next.position,predicted.position)<.0001f,"failure to settle");
            }
        }
        Require(after<before*.65f && angleAfter<angleBefore*.8f,"jitter did not decrease");
        Require(compensated<=lag+.000001f,"lead increased constant-speed lag");
        Debug.Log($"Controller test {mode} {hz} Hz: stationary tip RMS ratio {Mathf.Sqrt(after/before):F3}, angular error ratio {angleAfter/angleBefore:F3}, steady ramp mean lag {1000*lag/rampSamples:F3} -> {1000*compensated/rampSamples:F3} mm");
    }

    static void TestPivot(Mode mode)
    {
        var filter = new ScopePoseFilter();
        var offset = new Pose(new Vector3(.02f,.01f,.19f),Quaternion.Euler(23,5,10));
        Vector3 fixedTip = new Vector3(.23f,.7f,.54f);
        double now = 0;
        for (int i=0;i<180;i++)
        {
            now += i%2==0 ? .008 : .015;
            Quaternion r = Quaternion.AngleAxis(i*2,Vector3.up);
            Pose grip = new Pose(fixedTip-r*offset.position,r);
            Pose tip = PhysicalCalibration.Compose(grip,offset);
            Require(filter.Sample(tip,true,now,mode,true,out Pose display),"pivot hidden");
            Require(Vector3.Distance(display.position,fixedTip)<.00001f,"fixed pivot drift");
            Require(Degrees(display.rotation,tip.rotation)<12,"pivot angle or sign flip");
            filter.Sample(tip,true,now,mode,true,out Pose duplicate);
            Require(duplicate.position.Equals(display.position) && duplicate.rotation.Equals(display.rotation),"duplicate frame");
        }
    }

    static void TestRecovery(Mode mode)
    {
        var filter=new ScopePoseFilter();
        var first=new Pose(Vector3.zero,Quaternion.Euler(0,179,0));
        var close=new Pose(Vector3.right*.004f,Quaternion.Euler(0,-179,0));
        filter.Sample(first,true,0,mode,true,out _);
        Require(!filter.Sample(first,false,.01,mode,true,out _),"dropout must hide display");
        filter.Sample(close,true,.05,mode,true,out Pose resumed);
        Require(filter.Recovering && resumed.position.magnitude<.00001f,"short recovery");
        for (int i=1;i<=10;i++)
        {
            filter.Sample(close,true,.05+i*.01,mode,true,out resumed);
            Require(Degrees(close.rotation,resumed.rotation)<2.1f,"quaternion wrap");
        }
        Require(!filter.Recovering && Vector3.Distance(close.position,resumed.position)<.00001f,"recovery did not finish");
        filter.Sample(close,false,.17,mode,true,out _);
        var far = new Pose(Vector3.right,Quaternion.identity);
        filter.Sample(far,true,.19,mode,true,out Pose jump);
        Require(!filter.Recovering && jump.position==far.position,"stale interpolation across jump");
        Require(!filter.Sample(new Pose(Vector3.zero,new Quaternion()),true,.20,mode,true,out _),"invalid rotation");
        filter.Sample(first,true,1,mode,true,out Pose restart);
        Require(!filter.Recovering && restart.position==first.position,"long loss");
        filter.Reset();
        filter.Sample(close,true,1.01,mode,true,out Pose reset);
        Require(reset.position==close.position && !filter.Recovering,"reset");
    }
}
