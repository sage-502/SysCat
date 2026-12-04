using System;

namespace SysCat
{
    /// <summary>
    /// 렌더러가 표현할 동작. 코어(Animator)가 정하고, 렌더러는 이것을 자세/스프라이트로 옮기기만 한다.
    /// </summary>
    internal enum Act : byte
    {
        Sit,        // 앉아서 가만히 (정지)
        Wag,        // 앉아서 꼬리 흔들기
        Tilt,       // 앉아서 고개 갸웃
        Stretch,    // 기지개
        Walk,       // 걷기 (GaitPhase/GaitPeriod 사용)
        Run,        // 뛰기 (GaitPhase/GaitPeriod 사용)
        Sleep,      // 잠 (Clock으로 호흡)
        Weak,       // 웅크림 (정지)
        Sigh,       // 웅크린 채 한숨
        Flop,       // 축 늘어짐 (정지)
        Twitch,     // 늘어진 채 꼬리 경련
        Lifted,     // 드래그로 들려 있음 (Clock으로 흔들림)
        Drop,       // 내려놓은 직후 착지
        Happy       // 충전 시작 기쁨
    }

    /// <summary>한 프레임의 애니메이션 상태. 시간 단위는 모두 애니메이션 ms(속도 배율 적용 후).</summary>
    internal struct AnimState
    {
        public Act Act;
        public double T;            // 현재 동작(시퀀스) 시작 후 경과 시간
        public double Len;          // 시퀀스 길이 (시퀀스가 아니면 0)
        public double Clock;        // 누적 애니메이션 시간
        public double GaitPhase;    // 걷기/뛰기 위상 0..1
        public double GaitPeriod;   // 걷기/뛰기 한 걸음 길이
        public double Speed;        // 애니메이션 속도 배율 (실제 시간 = 애니메이션 시간 / Speed)
    }

    /// <summary>
    /// 애니메이션 상태와 시간을 관리한다: 동작 전환, 가끔 하는 행동(꼬리/갸웃/기지개 등)의 예약,
    /// 착지·기쁨 시퀀스, 걸음 위상과 속도. 그리는 방법은 모른다.
    /// </summary>
    internal sealed class Animator
    {
        enum Seq { None, Drop, Happy, Stretch, Wag, Tilt, Twitch, Sigh }

        readonly Random rng = new Random();
        Seq seq = Seq.None;
        double seqStart, seqLen, nextEvent, lastStretch = -1e9;
        Motion motion = Motion.Idle;
        double animT, lastDt;
        double gaitPhase, gaitSpeed;   // 걷기/뛰기 위상(0..1)과 현재 속도(0..1, 목표값으로 서서히 이동)

        public double Clock { get { return animT; } }

        /// <summary>창이 처음 보일 때: 첫 행동은 2.5초 뒤.</summary>
        public void Start() { nextEvent = animT + 2500; }

        public void Advance(double dtAnim)
        {
            lastDt = dtAnim;
            animT += dtAnim;
        }

        /// <summary>상태 엔진이 정한 동작을 반영. gaitTarget은 엔진이 계산한 걸음 속도(0..1).</summary>
        public void SetMotion(Motion m, double gaitTarget)
        {
            if (m == motion) return;
            // 걷기↔뛰기 전환 시 속도가 이어지도록: 가장 빠른 걷기 → 가장 느린 뛰기, 그 반대도 마찬가지
            if (motion == Motion.Walk && m == Motion.Run) gaitSpeed = 0;
            else if (motion == Motion.Run && m == Motion.Walk) gaitSpeed = 1;
            else if (m == Motion.Walk || m == Motion.Run) gaitSpeed = gaitTarget;
            motion = m;
            if (seq != Seq.Drop && seq != Seq.Happy) seq = Seq.None;
            nextEvent = animT + 1000 + rng.NextDouble() * 2000;
        }

        int lastNoticeTick;
        bool noticed;

        /// <summary>
        /// 마우스가 고양이 위에 잠시 머물렀을 때(호버): 앉아서 가만히 있으면 고개를 한 번 갸웃한다.
        /// 상태 표현을 덮지 않도록 앉아 있을 때만, 다른 행동 중이 아닐 때만, 실제 시간 8초에 한 번까지.
        /// tick은 Environment.TickCount. 반응했으면 true.
        /// </summary>
        public bool Notice(int tick)
        {
            if (motion != Motion.Idle || seq != Seq.None) return false;
            if (noticed && unchecked(tick - lastNoticeTick) < 8000) return false;
            noticed = true;
            lastNoticeTick = tick;
            StartSeq(Seq.Tilt, 1600);
            return true;
        }

        /// <summary>드래그 시작: 진행 중인 시퀀스를 끊는다.</summary>
        public void CancelSequence() { seq = Seq.None; }

        public void StartDrop() { StartSeq(Seq.Drop, 380); }
        public void StartHappy() { StartSeq(Seq.Happy, 2600); }

        void StartSeq(Seq s, double len)
        {
            seq = s;
            seqStart = animT;
            seqLen = len;
        }

        void EndSeq()
        {
            seq = Seq.None;
            double gapMin = 3500, gapMax = 8000;
            if (motion == Motion.Weak) { gapMin = 5000; gapMax = 9000; }
            else if (motion == Motion.Flop) { gapMin = 4000; gapMax = 9000; }
            nextEvent = animT + gapMin + rng.NextDouble() * (gapMax - gapMin);
        }

        void PickEvent()
        {
            switch (motion)
            {
                case Motion.Idle:
                    double r = rng.NextDouble();
                    if (animT - lastStretch > 40000 && r < 0.2) { StartSeq(Seq.Stretch, 2600); lastStretch = animT; }
                    else if (r < 0.78) StartSeq(Seq.Wag, 1800 + rng.NextDouble() * 1800);
                    else StartSeq(Seq.Tilt, 1600);
                    break;
                case Motion.Weak: StartSeq(Seq.Sigh, 1800); break;
                case Motion.Flop: StartSeq(Seq.Twitch, 900); break;
                default: nextEvent = double.MaxValue; break;
            }
        }

        /// <summary>정지 동작일 때 다음 행동까지 기다릴 실제 시간(ms, 50~2000).</summary>
        public int WaitUntilEvent(double speed)
        {
            double ms = (nextEvent - animT) / speed;
            if (ms < 50) ms = 50;
            if (ms > 2000) ms = 2000;
            return (int)ms;
        }

        /// <summary>현재 프레임의 동작을 정한다(예약된 행동의 시작/종료, 걸음 위상 진행 포함).</summary>
        public AnimState Step(bool dragging, double gaitTarget, double speed)
        {
            AnimState s = new AnimState();
            double t = animT;
            s.Clock = t;
            s.Speed = speed;

            if (dragging) { s.Act = Act.Lifted; return s; }

            if (seq != Seq.None && t >= seqStart + seqLen) EndSeq();
            if (seq == Seq.None && t >= nextEvent) PickEvent();
            if (seq != Seq.None) { s.T = t - seqStart; s.Len = seqLen; }

            if (seq == Seq.Drop) { s.Act = Act.Drop; return s; }
            if (seq == Seq.Happy) { s.Act = Act.Happy; return s; }

            switch (motion)
            {
                case Motion.Walk:
                case Motion.Run:
                {
                    // 속도는 CPU 평균에 비례하는 목표값을 향해 약 1.2초에 걸쳐 부드럽게 이동
                    gaitSpeed += (gaitTarget - gaitSpeed) * Math.Min(1.0, lastDt / 1200.0);
                    bool run = motion == Motion.Run;
                    double period = run ? 560 - 260 * gaitSpeed      // 뛰기: 한 걸음 560ms → 300ms
                                        : 1400 - 700 * gaitSpeed;    // 걷기: 1400ms → 700ms
                    gaitPhase = (gaitPhase + lastDt / period) % 1.0; // 위상 누적: 속도가 바뀌어도 끊기지 않음
                    s.Act = run ? Act.Run : Act.Walk;
                    s.GaitPhase = gaitPhase;
                    s.GaitPeriod = period;
                    return s;
                }
                case Motion.Sleep: s.Act = Act.Sleep; return s;
                case Motion.Weak: s.Act = seq == Seq.Sigh ? Act.Sigh : Act.Weak; return s;
                case Motion.Flop: s.Act = seq == Seq.Twitch ? Act.Twitch : Act.Flop; return s;
            }

            // 평상시: 앉아 있다가 가끔 꼬리 흔들기 / 고개 갸웃 / 기지개
            switch (seq)
            {
                case Seq.Wag: s.Act = Act.Wag; break;
                case Seq.Tilt: s.Act = Act.Tilt; break;
                case Seq.Stretch: s.Act = Act.Stretch; break;
                default: s.Act = Act.Sit; break;
            }
            return s;
        }
    }
}
