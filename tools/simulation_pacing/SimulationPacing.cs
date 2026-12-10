using System;
using System.Threading;

// Standalone pacing policy. The caller supplies clock ticks, complete-step
// batch size and coherent queue feedback; no engine or game types are used.
namespace SimulationPacing {
 public enum PacingMode { Capped=0, Uncapped=1, Adaptive=2 }

 public sealed class Feedback {
  public readonly long Stamp;
  public readonly int RateMilli;
  public readonly bool Blocked,Valid;
  public Feedback(long stamp,int rateMilli,bool blocked,bool valid){
   if(rateMilli<=0)throw new ArgumentOutOfRangeException("rateMilli");
   Stamp=stamp;RateMilli=rateMilli;Blocked=blocked;Valid=valid;
  }
 }

 public sealed class AdaptiveController {
  public double Rate=180;
  double lastChange,clearSince=-1,highSince=-1;
  public bool Blocked;
  public int Raises,Cuts;
  // Pressure is max(per-queue count/soft threshold), not the mean across
  // workers. Both arguments must describe the same coherent observation.
  public void Observe(double elapsedSeconds,double pressure,double instantPressure,bool hard,bool valid){
   double now=elapsedSeconds;
   if(!valid||hard){if(!Blocked){Rate=Math.Max(30,Rate*.85);Cuts++;}Blocked=true;clearSince=-1;highSince=-1;lastChange=now;return;}
   if(Blocked){if(pressure<.5){if(clearSince<0)clearSince=now;if(now-clearSince>=.4){Blocked=false;lastChange=now;}}else clearSince=-1;return;}
   if(pressure>1&&instantPressure>1){if(highSince<0)highSince=now;if(now-highSince>=.75&&now-lastChange>=.5){Rate=Math.Max(30,Rate*.9);Cuts++;lastChange=now;highSince=now;}}
   else {highSince=-1;if(pressure<.5&&instantPressure<.5&&now-lastChange>=.5){Rate=Math.Min(int.MaxValue/1000.0,Rate+10);Raises++;lastChange=now;}}
  }
 }

 public sealed class TicketPacer {
  volatile int mode;
  int seenMode;
  long nextDue,issued,held,probes;
  public PacingMode Mode {get{return (PacingMode)mode;}}
  public long Issued {get{return Interlocked.Read(ref issued);}}
  public long Held {get{return Interlocked.Read(ref held);}}
  public long DrainProbes {get{return Interlocked.Read(ref probes);}}
  public void SetMode(PacingMode value){if((int)value<0||(int)value>2)throw new ArgumentOutOfRangeException("value");mode=(int)value;}
  // Call only from the simulation coordinator under its normal ticket lock.
  // A returned1 permits one complete batch, never an increment of game time.
  // The caller must store the returned counter before its original decrement.
  public int Supply(int pending,int stepsPerTicket,long now,long frequency,Feedback feedback){
   if(pending<0||stepsPerTicket<=0)return pending;
   int active=mode;if(active!=seenMode){nextDue=0;seenMode=active;}
   if(active==0)return pending;
   if(active==1){if(pending!=0)return pending;Interlocked.Increment(ref issued);return 1;}
   if(frequency<=0)throw new ArgumentOutOfRangeException("frequency");
   bool blocked=feedback==null||!feedback.Valid||feedback.Blocked||now-feedback.Stamp>frequency/2;
   long interval=blocked?Math.Max(1,frequency/4):Math.Max(1,frequency*(long)stepsPerTicket*1000/feedback.RateMilli);
   if(nextDue!=0&&now<nextDue){Interlocked.Increment(ref held);return 0;}
   if(nextDue==0||now-nextDue>interval)nextDue=now+interval;else nextDue+=interval;
   if(blocked)Interlocked.Increment(ref probes);Interlocked.Increment(ref issued);return 1;
  }
 }
}
