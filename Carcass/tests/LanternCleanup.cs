using System;

namespace Carcass.ClientSide
{
    // The affine rig and harvesting fixture use different Unity doubles. Bridge
    // only the partial reset call so production Reset runs both cleanup paths.
    public static partial class Harvest
    {
        static Action resetLampRig;
        static partial void ResetLanterns() => resetLampRig();

        public static void CheckLanternCleanup(Action reset)
        {
            resetLampRig=reset;
            session=new ClientSession("departing");
            notice=focus="departing";
            stuns["departing"]=null;
            Retry["departing"]=1;
            submitted.Add(Guid.NewGuid(),null);
            retryDraw=7;
            Reset();
            if(session!=null || notice!=null || focus!=null || stuns.Count!=0 ||
               Retry.Count!=0 || submitted.Count!=0 || retryDraw!=0)
                throw new Exception("incomplete rabbit, harvesting, session or menu cleanup");
        }
    }
}
