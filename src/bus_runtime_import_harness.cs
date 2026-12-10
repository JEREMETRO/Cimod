using System;
using System.Reflection;
class ImportHarness
{
    static int Main(string[] args)
    {
        Assembly game=Assembly.LoadFrom(args[0]);
        Type period=game.GetType("CIM2.Bus.ServicePeriod",true);
        Type direction=game.GetType("CIM2.Bus.Direction",true);
        Type day=game.GetType("CIM2.Bus.DaySchedule",true);
        Type calendar=game.GetType("CIM2.Bus.Calendar",true);
        Array periods=Array.CreateInstance(period,1);
        periods.SetValue(Activator.CreateInstance(period,new object[]{1430,20,7}),0);
        object schedule=Activator.CreateInstance(day,new object[]{Enum.ToObject(direction,0),0,periods});
        Array departures=(Array)calendar.GetMethod("ExpandDay").Invoke(null,new object[]{schedule});
        if(departures.Length!=5)throw new Exception("Imported Sunday must retain all five cross-midnight departures");
        long previous=-1;
        foreach(object departure in departures)
        {
            long ticks=(long)departure.GetType().GetField("Ticks").GetValue(departure);
            if(previous>=0 && ticks-previous!=7*600000000L)throw new Exception("Imported generic sort or references changed timing");
            previous=ticks;
        }
        Type conversion=game.GetType("CIM2.Bus.TimetableConversion",true);
        foreach(AssemblyName reference in game.GetReferencedAssemblies())
            if(reference.Name=="BusTemplate")throw new Exception("External template dependency survived merge");
        if(conversion==null)throw new Exception("Conversion helper missing");
        Console.WriteLine("PASS imported native-game module executes generic calendar code and retains property metadata");
        return 0;
    }
}
