using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;

// The stock TCP reader dereferences a shared stream on every read and unconditionally
// marks the session disconnected in its finally block. Pin each worker to its own stream.
internal static class DuoRelay {
    static FieldInfo stream,worker,mutex,connected;
    [ThreadStatic] static NetworkStream mine;
    public static void Install(Harmony h){
        var t=AccessTools.TypeByName("SilksongMultiplayer.RelayClient");
        stream=AccessTools.Field(t,"stream");worker=AccessTools.Field(t,"readThread");
        mutex=AccessTools.Field(t,"stateLock");connected=AccessTools.Field(t,"<IsConnected>k__BackingField");
        if(stream==null||worker==null||mutex==null||connected==null||stream.FieldType!=typeof(NetworkStream))return;
        h.Patch(AccessTools.Method(t,"ReadLoop"),new HarmonyMethod(typeof(DuoRelay),"Begin"),null,new HarmonyMethod(typeof(DuoRelay),"Route"));
    }
    static bool Owner(){return Object.ReferenceEquals(worker.GetValue(null),Thread.CurrentThread);}
    static bool Begin(){lock(mutex.GetValue(null)){if(!Owner())return false;mine=(NetworkStream)stream.GetValue(null);return mine!=null;}}
    static NetworkStream StreamForReader(){return mine;}
    static bool StillCurrent(){return Owner() && (bool)connected.GetValue(null);}
    static void Finish(bool value){lock(mutex.GetValue(null)){if(Owner())connected.SetValue(null,value);mine=null;}}
    static IEnumerable<CodeInstruction> Route(IEnumerable<CodeInstruction> instructions){
        foreach(var i in instructions){
            if(i.opcode==OpCodes.Ldsfld && Object.Equals(i.operand,stream)){i.opcode=OpCodes.Call;i.operand=AccessTools.Method(typeof(DuoRelay),"StreamForReader");}
            var method=i.operand as MethodInfo;
            if(i.opcode==OpCodes.Call && method!=null && method.DeclaringType==stream.DeclaringType){
                if(method.Name=="get_IsConnected")i.operand=AccessTools.Method(typeof(DuoRelay),"StillCurrent");
                if(method.Name=="set_IsConnected")i.operand=AccessTools.Method(typeof(DuoRelay),"Finish");
            }
            yield return i;
        }
    }
}
