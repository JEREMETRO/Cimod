using System;
using SimulationPacing;

class PacingChecks {
 static int checks;
 static void Check(bool ok,string name){checks++;if(!ok)throw new Exception(name);}
 static void Main(){
  TicketPacer p=new TicketPacer();
  Check(p.Mode==PacingMode.Capped,"default capped");
  Check(p.Supply(7,3,-1000,1000,null)==7,"original wall credits");
  p.SetMode(PacingMode.Adaptive);
  Feedback f=new Feedback(-1000,180000,false,true);
  Check(p.Supply(-1,3,-1000,1000,f)==-1,"shutdown sentinel");
  Check(p.Supply(7,0,-1000,1000,f)==7,"pause");
  Check(p.Supply(0,3,-1000,1000,f)==1,"negative clock epoch first ticket");
  Check(p.Supply(7,3,-999,1000,f)==0,"hold wall credits between due times");
  Check(p.Supply(0,3,-984,1000,f)==1,"due complete batch");
  p.SetMode(PacingMode.Capped);Check(p.Supply(7,3,-983,1000,null)==7,"disable restores original");
  p.SetMode(PacingMode.Uncapped);Check(p.Supply(0,3,0,1000,null)==1&&p.Supply(7,3,0,1000,null)==7,"raw mode compatibility");
  p.SetMode(PacingMode.Adaptive);
  Check(p.Supply(0,3,1000,1000,new Feedback(0,180000,false,true))==1,"stale feedback drain ticket");
  Check(p.Supply(8,3,1001,1000,null)==0,"sparse probe interval");
  Check(p.Supply(0,3,1250,1000,null)==1,"next drain ticket");
  p=new TicketPacer();p.SetMode(PacingMode.Adaptive);
  Check(p.Supply(0,3,1000,1000,new Feedback(1000,180000,false,true))==1,"fresh start");
  Check(p.Supply(0,3,2000,1000,new Feedback(2000,180000,false,true))==1,"one late ticket");
  Check(p.Supply(0,3,2001,1000,new Feedback(2001,180000,false,true))==0,"no post-pause catchup burst");
  AdaptiveController c=new AdaptiveController();
  c.Observe(1,0,0,false,true);double before=c.Rate;
  Check(before>180,"idle growth");
  c.Observe(2,2,0,false,true);Check(c.Rate==before,"drained EWMA tail");
  c.Observe(3,2,2,false,true);Check(c.Rate==before,"transient burst");
  c.Observe(3.8,2,2,false,true);Check(c.Rate<before,"persistent pressure");
  c.Observe(4,5,5,true,true);Check(c.Blocked,"hard pressure");
  c.Observe(5,0,0,false,true);c.Observe(5.5,0,0,false,true);Check(!c.Blocked,"recovery hysteresis");
  c.Observe(6,0,0,false,false);Check(c.Blocked,"invalid feedback");
  c=new AdaptiveController();for(int i=1;i<=100;i++)c.Observe(i*.5,0,0,false,true);
  Check(c.Rate>300,"no fixed 300 ceiling");
  Console.WriteLine("PASS portable pacing checks="+checks);
 }
}
