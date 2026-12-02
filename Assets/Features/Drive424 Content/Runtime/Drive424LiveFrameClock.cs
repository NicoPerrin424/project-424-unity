using System;
using UnityEngine;
using UnityEngine.LowLevel;
namespace Perrinn.Drive424
{
    // One frame reference before physics; wall timestamps can then include work inside Update.
    public static class Drive424LiveFrameClock
    {
        public static double Wall {get;private set;}
        public static double Simulation {get;private set;}
        public static int Frame {get;private set;}=-1;
        struct FrameMarker{}
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void Install()
        {
            var loop=PlayerLoop.GetCurrentPlayerLoop();
            for(int i=0;i<loop.subSystemList.Length;i++)if(loop.subSystemList[i].type==typeof(UnityEngine.PlayerLoop.EarlyUpdate)) {
                var phase=loop.subSystemList[i];var old=phase.subSystemList;
                foreach(var item in old)if(item.type==typeof(FrameMarker))return;
                var added=new PlayerLoopSystem[old.Length+1];Array.Copy(old,0,added,1,old.Length);
                added[0]=new PlayerLoopSystem {type=typeof(FrameMarker),updateDelegate=Capture};phase.subSystemList=added;loop.subSystemList[i]=phase;
                PlayerLoop.SetPlayerLoop(loop);return;
            }
            throw new InvalidOperationException("EarlyUpdate frame reference unavailable");
        }
        static void Capture(){Wall=Drive424PairClient.Now;Simulation=Time.timeAsDouble;Frame=Time.frameCount;}
        public static double AtPoll(double now,double fallback)=>Frame==Time.frameCount && now>=Wall
            ?Simulation+(now-Wall)*Math.Max(.0001f,Time.timeScale):fallback;
    }
}
