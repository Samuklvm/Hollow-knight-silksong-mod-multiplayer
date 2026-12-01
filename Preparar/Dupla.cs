using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using HarmonyLib;
using Steamworks;
using UnityEngine;
using UnityEngine.SceneManagement;

[assembly: AssemblyVersion("1.11.0.0")]

// All Steam and Unity operations run on the main thread.
[BepInDependency("com.XvX")]
[BepInPlugin("br.xvx.dupla", "Campanhas cooperativas", "1.11.0")]
public sealed partial class Dupla : BaseUnityPlugin {
    static Dupla d;
    const string Prefix="xvxduo1_", Marker="__XvXDuo_v1";
    Type roomType;
    FieldInfo roomId;
    UnityEngine.Object room;
    CSteamID lobby, self, peer;
    string pair="", nonce="", mode="", campaign="", session="", notice="";
    int slot=-1;
    bool active, hydrated, invoking, enteredWorld, exiting;
    float poll, nextScan, expires, nextPulse, seenPulseAt, nextHandback;
    float interrupted=-1,oldScale;bool paused;
    void ResumeClock(){if(paused && Time.timeScale==0)Time.timeScale=oldScale;paused=false;interrupted=-1;}
    Action launch;
    readonly Dictionary<string,string> sent=new Dictionary<string,string>();
    readonly Dictionary<string,int> occurrences=new Dictionary<string,int>();
    readonly List<FieldInfo> flags=new List<FieldInfo>();
    static readonly BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static string Hash(string s){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-","").ToLowerInvariant().Substring(0,32);}
    static string NewId(){return Guid.NewGuid().ToString("N");}
    static bool Id(string s){Guid g;return Guid.TryParseExact(s,"N",out g);}
    
    const float RecoverSeconds=45f;
    float noticeSince,exitArmedUntil;
    void Tell(string s){if(s!=notice || Time.realtimeSinceStartup>=expires)noticeSince=Time.realtimeSinceStartup;notice=s;expires=Time.realtimeSinceStartup+7;}
    sealed class AvatarLabel{
        public Component partnerAvatar;
        public SpriteRenderer body;
        public CSteamID avatarOwner;
        public string avatarName;
        public float nextNameLookup;
        public UnityEngine.UI.Text originalName;
        public bool hiddenByUs;
        public void RestoreName(){if(hiddenByUs && originalName)originalName.enabled=true;hiddenByUs=false;}
    }
    readonly Dictionary<CSteamID,AvatarLabel> labels=new Dictionary<CSteamID,AvatarLabel>();
    void RestoreName(){foreach(var label in labels.Values)label.RestoreName();}

    bool quitting;
    FieldInfo avatarScene;
    GUIStyle nameStyle,noticeStyle;
    static void AvatarReady(Component __instance,CSteamID __0){
        if(!d || __0==SteamUser.GetSteamID())return;
        d.Diag("INFO","avatar.criado","Avatar remoto inicializado.");AvatarLabel old;if(d.labels.TryGetValue(__0,out old))old.RestoreName();
        var label=new AvatarLabel{partnerAvatar=__instance,avatarOwner=__0};d.labels[__0]=label;

        var name=__instance.transform.Find("nameCanva/nameText");
        label.originalName=name?name.GetComponent<UnityEngine.UI.Text>():null;
    }
    void DrawPartnerName(){foreach(var label in labels.Values)DrawAvatar(label);}
    void DrawAvatar(AvatarLabel label){
        if(!active || exiting || paused || waitingWorld || !label.partnerAvatar || !roster.Contains(label.avatarOwner) ||
            !label.partnerAvatar.gameObject.activeInHierarchy || avatarScene==null ||
            (string)avatarScene.GetValue(label.partnerAvatar)!=SceneManager.GetActiveScene().name){label.RestoreName();return;}
        SceneCompanion proxy;if(companions.TryGetValue(label.avatarOwner,out proxy) && proxy.body && proxy.body.enabled){label.RestoreName();return;}
        var camera=Camera.main;if(!camera){label.RestoreName();return;}
        var point=camera.WorldToViewportPoint(label.partnerAvatar.transform.position+Vector3.up*1.65f);
        if(point.z<=0 || point.x<0 || point.x>1 || point.y<0 || point.y>1){label.RestoreName();return;}
        if(Time.realtimeSinceStartup>=label.nextNameLookup){
            label.avatarName=SteamFriends.GetFriendPersonaName(label.avatarOwner);label.nextNameLookup=Time.realtimeSinceStartup+5;
        }
        if(String.IsNullOrWhiteSpace(label.avatarName)){label.RestoreName();return;}
        if(label.originalName && label.originalName.enabled){label.originalName.enabled=false;label.hiddenByUs=true;}
        if(nameStyle==null)nameStyle=new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter,richText=false};
        nameStyle.fontSize=Mathf.Clamp(Screen.height/57,13,23);
        float width=Mathf.Min(Screen.width,Mathf.Min(300,nameStyle.CalcSize(new GUIContent(label.avatarName)).x+20));
        float height=nameStyle.fontSize+12;
        var box=new Rect(Mathf.Clamp(point.x*Screen.width-width/2,0,Screen.width-width),
            Mathf.Clamp((1-point.y)*Screen.height-height,0,Screen.height-height),width,height);
        GUI.Box(box,GUIContent.none);GUI.Label(box,label.avatarName,nameStyle);
    }
    void RequestGameplayExit(){
        float now=Time.realtimeSinceStartup;
        if(exitArmedUntil>now){exitArmedUntil=0;ExitPair();return;}
        exitArmedUntil=now+4;
    }
    void OnGUI(){
        if(quitting)return;
        DrawPartnerName();
        DrawCompanionNames();
        DrawPings();
        DrawGroupPanel();
        DrawCampaignUI();
        if(BotControlsVisible())DrawBotControls();
    }
    bool botCursorOwned,previousCursorVisible;
    CursorLockMode previousCursorLock;
    GUIStyle botButtonStyle;
    bool BotControlsVisible(){return bot!=null && active && enteredWorld && !exiting && (!waitingWorld || paused);}
    void UpdateBotCursor(){
        if(!BotControlsVisible() && !GateSkipVisible()){ReleaseBotCursor();return;}
        if(!botCursorOwned){
            previousCursorVisible=Cursor.visible;
            previousCursorLock=Cursor.lockState;
            botCursorOwned=true;
        }
        if(Cursor.lockState!=CursorLockMode.None)Cursor.lockState=CursorLockMode.None;
        if(!Cursor.visible)Cursor.visible=true;
    }
    void ReleaseBotCursor(){
        if(!botCursorOwned)return;
        Cursor.lockState=previousCursorLock;Cursor.visible=previousCursorVisible;botCursorOwned=false;
    }
    void ToggleBotLink(){
        bot.offline=!bot.offline;
        Diag("INFO","teste.udp","offline="+bot.offline);
        Tell(bot.offline?"Bot desconectado":"Bot reconectado");
    }
    void LogBotTraffic(){
        Diag("INFO","teste.udp","rx_bot="+bot.received+" rx_jogo="+bot.returned+" mapa="+(bot.Read("map")!="")+" progresso="+(bot.Read("flags")!=""));
        Tell("Diagnóstico do bot gravado");
    }
    void DrawBotControls(){
        Rect area=Screen.safeArea;
        float width=Mathf.Min(300,area.width*.38f);
        float height=Mathf.Clamp(area.height*.052f,32,50);
        var row=new Rect(area.xMax-width-12,Screen.height-area.yMax+12,width,height);
        if(botButtonStyle==null)botButtonStyle=new GUIStyle(GUI.skin.button){wordWrap=true};
        botButtonStyle.font=campaignFont?campaignFont:GUI.skin.font;
        botButtonStyle.fontSize=Mathf.Clamp((int)(height*.42f),13,21);
        if(GUI.Button(row,L(bot.offline?"Reconectar bot":"Desconectar bot"),botButtonStyle))ToggleBotLink();
        row.y+=height+4;
        if(GUI.Button(row,L("Registrar diagnóstico"),botButtonStyle))LogBotTraffic();
    }
    string offer="",ignoredOffer="",acceptedOffer="";
    bool acceptingOffer,waitingWorld,holdingWorld;
    float worldScale;
    void ReleaseWorld(){
        if(holdingWorld && Time.timeScale==0)Time.timeScale=worldScale;
        holdingWorld=false;
    }
    float offerPoll,worldDeadline,stageStart;
    Font campaignFont;
    UnityEngine.EventSystems.EventSystem blockedMenu;
    // Two connected loopback sockets have distinct ephemeral ports. Only the
    // campaign test slots use this transport. The normal lobby still uses Steam.
    sealed class LocalBot : IDisposable {
        readonly System.Net.Sockets.UdpClient hostSocket, botSocket;
        readonly Dictionary<string,string> replies=new Dictionary<string,string>();
        string ticket="",botNonce="",agreement="";
        int pulse;
        float heartbeat,readyAt;
        public bool offline;
        public int received,returned;
        public LocalBot(){
            var loop=System.Net.IPAddress.Loopback;
            hostSocket=new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(loop,0));
            try{
                botSocket=new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(loop,0));
                hostSocket.Connect((System.Net.IPEndPoint)botSocket.Client.LocalEndPoint);
                botSocket.Connect((System.Net.IPEndPoint)hostSocket.Client.LocalEndPoint);
            }catch{Dispose();throw;}
        }
        public void Dispose(){if(hostSocket!=null)hostSocket.Close();if(botSocket!=null)botSocket.Close();}
        static void Write(System.Net.Sockets.UdpClient socket,string key,string value){
            var bytes=Encoding.UTF8.GetBytes(key+"\t"+value);socket.Send(bytes,bytes.Length);
        }
        public void Send(string key,string value){if(!offline)Write(hostSocket,key,value);}
        public string Read(string key){string value;return replies.TryGetValue(key,out value)?value:"";}
        static void Drain(System.Net.Sockets.UdpClient socket,Action<string,string> accept){
            System.Net.IPEndPoint sender=null;
            for(int i=0;i<128 && socket.Available>0;i++){
                string data=Encoding.UTF8.GetString(socket.Receive(ref sender));int cut=data.IndexOf('\t');
                if(cut>0)accept(data.Substring(0,cut),data.Substring(cut+1));
            }
        }
        void Respond(string key,string value){
            received++;
            if(key=="offer18" && value!=""){
                var offer=value.Split('|');if(offer.Length!=4 || !Id(offer[3]))return;
                if(ticket!=offer[3]){
                    replies.Clear();ticket=offer[3];botNonce=NewId();
                    agreement=Hash(offer[0]+"|"+offer[1]+"|"+ticket+"|"+botNonce);
                    readyAt=Time.realtimeSinceStartup+2;
                }
                Write(botSocket,"hello",offer[2]+"|"+botNonce);
                Write(botSocket,"accept18",ticket+"|"+botNonce);
                return;
            }
            if(agreement=="" || !value.StartsWith(agreement,StringComparison.Ordinal))return;
            if(key=="groupAck18" && value==agreement){Write(botSocket,key,agreement);return;}
            if(key=="map"){
                var fields=value.Split('|');float x;
                if(fields.Length>=7 && MapNumber(fields[3],out x)){
                    fields[3]=(x+3f).ToString("R",MapCulture);value=String.Join("|",fields);
                }
            }
            if(key=="map" || key=="ping" || key=="skip" || key=="flags" || key.StartsWith("door") || key.StartsWith("v"))Write(botSocket,key,value);
        }
        public void Tick(float now){
            if(offline)return;
            Drain(botSocket,Respond);
            if(agreement!="" && now>=heartbeat){
                heartbeat=now+1;Write(botSocket,"pulse",agreement+"|"+(++pulse));
                if(now>=readyAt)Write(botSocket,"world17",agreement);
            }
            Drain(hostSocket,delegate(string k,string v){replies[k]=v;returned++;});
        }
    }
    LocalBot bot;
    bool testPage;
    const int TestStart=20001;
    static bool TestIndex(int index){return index>=TestStart && index<TestStart+4;}
    void CloseTest(){
        ReleaseBotCursor();if(bot!=null)bot.Dispose();bot=null;testPage=false;
        roster=new CSteamID[0];others=new CSteamID[0];rosterKey="";sent.Clear();
    }
    void OpenTest(){
        if(bot!=null || active || launch!=null || HasModal() || !startRow || !startRow.IsInteractable())return;
        IdentitySafe();if(lobby.IsValid()){Tell("Saia da sala antes do teste");return;}
        LeavePage();
        try{bot=new LocalBot();}catch(System.Net.Sockets.SocketException e){Tell("Teste local indisponível");Logger.LogWarning(e);return;}
        testPage=true;catalogue.Clear();page=0;
        for(int i=0;i<4;i++)catalogue.Add(TestStart+i);
        duoPage=true;wantedNew=true;focusedSlot=-1;openingDuoSlots=true;
        try{LoadCards(false);UIManager.instance.UIGoToProfileMenu();}
        catch{CloseTest();throw;}finally{openingDuoSlots=false;}
    }
    bool Host(){return bot!=null ||  SteamMatchmaking.GetLobbyOwner(lobby)==self;}
    bool HasModal(){return offer!="" || launch!=null || (waitingWorld && enteredWorld && hydrated && !exiting);}
    void MenuInput(bool block){
        if(!block){
            if(blockedMenu)blockedMenu.enabled=true;
            blockedMenu=null;return;
        }
        var es=UnityEngine.EventSystems.EventSystem.current;
        if(es && es.enabled){blockedMenu=es;es.enabled=false;}
    }
    // Offer binds the lobby, original pair, mode and a fresh host nonce.
    bool ValidOffer(string value){
        if(value.Length>220)return false;
        var a=value.Split('|');
        if(a.Length!=4 || a[0]!=lobby.ToString() || a[1]!=Pair() || !Id(a[3]))return false;
        if(a[2].StartsWith("load-"))return Id(a[2].Substring(5));
        return a[2]=="new-False-False" || a[2]=="new-True-False" || a[2]=="new-False-True" || a[2]=="new-True-True";
    }
    void WatchHost(float now){
        if(active || launch!=null || now<offerPoll)return;
        offerPoll=now+.45f;
        if(SceneManager.GetActiveScene().name!="Menu_Title" || !IdentitySafe() || Host()){offer="";return;}
        string next=Read("offer18");
        if(next==ignoredOffer || !ValidOffer(next)){offer="";return;}
        if(next!=offer){offer=next;stageStart=Time.unscaledTime;}
    }
    int GuestSlot(string choice){
        bool fresh=choice.StartsWith("new-");int found=-1;
        for(int i=1;i<FirstDuoSlot+Capacity+4;i++){
            if(i==5)i=FirstDuoSlot;
            string tag=Binding(i);
            if(fresh){
                if(Virtual(i) && tag=="" && !File.Exists(FileFor(i)) && !File.Exists(FileFor(i)+".bak"))return i;
            }else if(tag==Pair()+"."+choice.Substring(5) && (!Virtual(i) || File.Exists(FileFor(i)))){
                if(found!=-1)return -1;found=i;
            }
        }
        return found;
    }
    void ReplyOffer(bool yes){
        string value=offer;offer="";ignoredOffer=value;
        if(!IdentitySafe() || Host() || !ValidOffer(value) || Read("offer18")!=value)return;
        var a=value.Split('|');int index=yes?GuestSlot(a[2]):-1;
        if(index<0){Send("decline18",a[3]);if(yes)Tell("Espaço de campanha indisponível");return;}
        var ui=UIManager.instance;var gm=GameManager.instance;if(!ui || !gm)return;
        bool fresh=a[2].StartsWith("new-");
        focusedSlot=index;wantedNew=fresh;acceptingOffer=true;
        try{
            object[] args=fresh?new object[]{a[2].Split('-')[1]=="True",a[2].Split('-')[2]=="True"}:new object[]{index};
            var method=AccessTools.Method(typeof(UIManager),fresh?"StartNewGame":"UIContinueGame",fresh?new[]{typeof(bool),typeof(bool)}:new[]{typeof(int)});
            if(fresh)gm.profileID=index;
            Choose(index,fresh,ui,method,args);
            if(launch!=null){acceptedOffer=value;Send("accept18",a[3]+"|"+nonce);}
        }finally{acceptingOffer=false;}
    }
    void DrawCampaignUI(){
        if(modelText && modelText.font)campaignFont=modelText.font;
        float clock=Time.realtimeSinceStartup;
        if(!HasModal() && !paused && clock>=expires)return;
        var old=GUI.color;var oldFont=GUI.skin.font;
        if(campaignFont)GUI.skin.font=campaignFont;
        try{
            bool modal=HasModal() && !paused;
            Rect safe=Screen.safeArea;
            float w=Mathf.Min(safe.width*.86f,modal?680f:570f);
            float x=safe.x+(safe.width-w)/2, bottom=Screen.height-safe.y;
            string msg=notice=="Selecione o slot {0} da campanha escolhida."?String.Format(L(notice),focusedSlot):L(notice);
            if(noticeStyle==null)noticeStyle=new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter,wordWrap=true,richText=false};
            var style=noticeStyle;style.font=campaignFont?campaignFont:oldFont;style.fontSize=Mathf.Clamp(Screen.height/48,14,24);
            if(modal){
                GUI.color=new Color(.025f,.03f,.055f,.96f);GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),Texture2D.whiteTexture);
                GUI.color=old;
                string title=offer!=""?L("Convite de campanha"):L("Campanhas em dupla");
                float y=Screen.height*.34f;
                GUI.Label(new Rect(x,y,w,55),title,style);
                GUI.color=new Color(.83f,.76f,.60f,1);GUI.DrawTexture(new Rect(x+w*.2f,y+55,w*.6f,1),Texture2D.whiteTexture);GUI.color=old;
                if(offer!=""){
                    var a=offer.Split('|');string modeName=a[2].StartsWith("load-")?L("Campanha vinculada"):L("Nova dupla");
                    if(a[2].StartsWith("new-True"))modeName+=" · "+L("Morte permanente");
                    if(a[2].EndsWith("-True"))modeName+=" · "+L("Desafio de chefes");
                    msg=PeerName(peer.ToString())+"   ·   "+modeName;
                }else msg=(waitingWorld?L("Carregando a dupla"):L("Aguardando confirmação"))+"   "+readyCount+" / "+roster.Length;
                GUI.Label(new Rect(x,y+60,w,55),msg,style);
                float phase=Mathf.PingPong(Mathf.Max(0,Time.unscaledTime-stageStart)*.65f,1);
                int confirmed=offer!=""?0:readyCount;
                for(int member=0;member<roster.Length;member++){
                    float alpha=member<confirmed?1f:member==confirmed?.35f+phase*.45f:.24f;
                    GUI.color=new Color(.86f,.8f,.68f,alpha);
                    GUI.DrawTexture(new Rect(x+w*.5f+(member-(roster.Length-1)*.5f)*24-8,y+119,16,2),Texture2D.whiteTexture);
                }
                GUI.color=old;
                if(offer!=""){
                    if(GUI.Button(new Rect(x+w*.12f,y+144,w*.36f,40),L("Confirmar")))ReplyOffer(true);
                    else if(GUI.Button(new Rect(x+w*.52f,y+144,w*.36f,40),L("Cancelar")))ReplyOffer(false);
                }else if(GUI.Button(new Rect(x+w*.29f,y+144,w*.42f,40),L(active && exitArmedUntil>clock?"Confirmar":"Cancelar espera"))){if(active)RequestGameplayExit();else Reset();}
            }else{
                if(paused){
                    int remaining=Mathf.Max(0,Mathf.CeilToInt(RecoverSeconds-(clock-interrupted)));
                    msg=L("Reconectando à dupla… A campanha está pausada.")+"  ·  "+remaining+" s"+(missingNames==""?"":"\n"+missingNames);
                }
                float fade=paused?1:Mathf.Clamp01(Mathf.Min((clock-noticeSince)*6,(expires-clock)*3));
                float h=Mathf.Max(36,style.CalcHeight(new GUIContent(msg),w-22)+12);
                float y=bottom-h-(paused?82:36)+(1-fade)*6;
                GUI.color=new Color(.035f,.045f,.065f,.87f*fade);GUI.DrawTexture(new Rect(x,y,w,h),Texture2D.whiteTexture);GUI.color=old;
                GUI.color=new Color(old.r,old.g,old.b,old.a*fade);GUI.Label(new Rect(x+10,y,w-20,h),msg,style);GUI.color=old;
                if(paused && GUI.Button(new Rect(x+w*.25f,y+h+4,w*.5f,32),L(exitArmedUntil>clock?"Confirmar":"Sair da campanha")))RequestGameplayExit();
                else if(!paused && GateSkipVisible() && GUI.Button(new Rect(x+w*.25f,y+h+4,w*.5f,32),L("Seguir sem o grupo")))gateSkip=true;
            }
        }finally{GUI.skin.font=oldFont;GUI.color=old;}
    }
    StreamWriter diagWriter;
    string diagPath, diagScene="";
    readonly Dictionary<string,float> diagSeen=new Dictionary<string,float>();
    float diagWindow;
    int diagCount,diagRepeated,diagExcess;
    static readonly System.Text.RegularExpressions.Regex SteamNumber=new System.Text.RegularExpressions.Regex(@"\b7[0-9]{16}\b");
    static string SafeDiag(string value,int limit){
        if(String.IsNullOrEmpty(value))return "";
        value=value.Substring(0,Math.Min(limit,value.Length)).Replace("\r","").Replace("\n"," | ").Replace("\t"," ");
        return SteamNumber.Replace(value,"[SteamID]");
    }
    void OpenDiagnostics(){
        try{
            var root=Path.Combine(Paths.BepInExRootPath,"diagnostico");Directory.CreateDirectory(root);
            diagPath=Path.Combine(root,"multiplayer.log");
            if(File.Exists(diagPath)){
                string previous=Path.Combine(root,"multiplayer-anterior.log");
                if(File.Exists(previous))File.Replace(diagPath,previous,null);else File.Move(diagPath,previous);
            }
            diagWriter=new StreamWriter(diagPath,false,new UTF8Encoding(false)){AutoFlush=true};
            diagWindow=Time.realtimeSinceStartup;
            Application.logMessageReceived+=UnityDiagnostic;
            SceneManager.activeSceneChanged+=DiagSceneChange;
            diagScene=SceneManager.GetActiveScene().name;
            Diag("INFO","sessao.inicio","mod="+Info.Metadata.Version+" jogo="+Application.version+" unity="+Application.unityVersion);
        }catch(Exception e){StopDiagnostics();Logger.LogWarning("Diagnóstico indisponível: "+e.Message);}
    }
    void StopDiagnostics(){
        Application.logMessageReceived-=UnityDiagnostic;
        SceneManager.activeSceneChanged-=DiagSceneChange;
        var writer=diagWriter;diagWriter=null;if(writer!=null)try{writer.Dispose();}catch(IOException){}
    }
    void DiagSceneChange(Scene before,Scene after){
        diagScene=after.name;Diag("INFO","cena.mudou","anterior="+before.name);
    }
    void Diag(string level,string code,string detail){
        if(diagWriter==null)return;
        try{
            if(diagWriter.BaseStream.Length>1024*1024){
                diagWriter.Dispose();diagWriter=null;
                var backup=Path.ChangeExtension(diagPath,"parte-anterior.log");
                if(File.Exists(backup))File.Replace(diagPath,backup,null);else File.Move(diagPath,backup);
                diagWriter=new StreamWriter(diagPath,false,new UTF8Encoding(false)){AutoFlush=true};
            }
            diagWriter.WriteLine("{0:yyyy-MM-ddTHH:mm:ss.fffZ} [{1}] {2} cena={3} campanha={4} pausa_rede={5} | {6}",
                DateTime.UtcNow,level,code,SafeDiag(diagScene,80),active,paused,SafeDiag(detail,1800));
        }catch(Exception){StopDiagnostics();}
    }
    void UnityDiagnostic(string message,string stack,LogType type){
        if(diagWriter==null || String.IsNullOrEmpty(message))return;
        bool relay=message.IndexOf("[Relay]",StringComparison.OrdinalIgnoreCase)>=0;
        if(!relay && type!=LogType.Error && type!=LogType.Exception && type!=LogType.Assert)return;
        float now=Time.realtimeSinceStartup;
        if(now-diagWindow>=15)FlushDiagnosticCounts(now);
        string key=SafeDiag(message,220);float seen;
        if(diagSeen.TryGetValue(key,out seen) && now-seen<15){diagRepeated++;return;}
        if(diagCount>=30){diagExcess++;return;}
        diagCount++;diagSeen[key]=now;
        string code=relay?"rede.relay":"unity."+type.ToString().ToLowerInvariant();
        string note=relay && message.Contains("重置连接")?"Sem mensagens do parceiro; XvX tentou reiniciar a conexão. ":"";
        Diag(relay?"AVISO":"ERRO",code,note+SafeDiag(message,500)+" "+SafeDiag(stack,1000));
    }
    void FlushDiagnosticCounts(float now){
        if(diagRepeated+diagExcess>0)Diag("INFO","log.resumo","repetidos="+diagRepeated+" excedentes="+diagExcess);
        diagSeen.Clear();diagWindow=now;diagCount=diagRepeated=diagExcess=0;
    }
    void OnApplicationQuit(){quitting=true;ReleaseBossHold();if(bot!=null)CloseTest();ResumeClock();ReleaseWorld();FlushDiagnosticCounts(Time.realtimeSinceStartup);Diag("INFO","jogo.encerrando","Unity solicitou encerramento.");ResumeClock();StopDiagnostics();}
    void Awake(){
        d=this;OpenDiagnostics();BindShortcuts();roomType=AccessTools.TypeByName("SilksongMultiplayer.RoomManager");if(roomType==null)throw new InvalidOperationException("XvX ausente");
        roomId=AccessTools.Field(roomType,"currentRoomID");
        using(var flagsReader=new StreamReader(typeof(Dupla).Assembly.GetManifestResourceStream("DuoFlags.txt")))
        while(!flagsReader.EndOfStream){
            string k=flagsReader.ReadLine();
            var f=typeof(PlayerData).GetField(k,F);if(f==null||f.FieldType!=typeof(bool)){Logger.LogWarning("Indicador indisponível nesta versão: "+k);flags.Add(null);continue;}flags.Add(f);
        }
        var h=new Harmony("br.xvx.dupla");
        InstallTitle(h);
        var avatar=roomType.Assembly.GetType("SilksongMultiplayer.PlayerAvatar")??roomType.Assembly.GetType("PlayerAvatar");
        if(avatar!=null){avatarScene=AccessTools.Field(avatar,"mapName");Hook(h,avatar,"Initialize",null,"AvatarReady");}
        Hook(h,typeof(UnityEngine.UI.SaveSlotButton),"OnSubmit","SubmitProfile",null);
        Hook(h,typeof(UIManager),"UIReturnToMainMenu","ReturnFromProfiles",null);
        Hook(h,typeof(UIManager),"UIGoToMainMenu","ReturnFromProfiles",null);
        Hook(h,typeof(UIManager),"UIGoToProfileMenu","ProfileMenuOpening",null);
        Hook(h,typeof(UIManager),"StartNewGame","ChooseNew",null);
        foreach(var m in typeof(UIManager).GetMethods(F).Where(x=>x.Name=="UIContinueGame")){
            h.Patch(m,new HarmonyMethod(typeof(Dupla),m.GetParameters().Length==1?"ChooseLoad":"ChoosePreloaded"));
        }
        Hook(h,typeof(GameManager),"StartNewGame","GuardNew","NewStarted");
        Hook(h,typeof(GameManager),"LoadGameFromUI","GuardLoad",null);
        Hook(h,typeof(GameManager),"LoadGame","GuardRead",null);
        Hook(h,typeof(GameManager),"SetLoadedGameData","GuardData","Loaded");
        Hook(h,typeof(GameManager),"ContinueGame","GuardContinue",null);
        Hook(h,typeof(GameManager),"GetSaveGameData",null,"Stamp");
        Hook(h,typeof(GameManager),"SaveGameData","GuardWrite",null);
        Hook(h,typeof(GameManager),"ClearSaveFile","ClearSlot",null);
        foreach(var method in new[]{"StartVideo","Skip"})Hook(h,typeof(CinematicPlayer),method,null,"Gate");
        // FastTravelCutscene fica fora: viajar de Sino é uma ação individual e travava quem viajava sozinho.
        foreach(var m in new[]{"Start","Skip"})Hook(h,typeof(CutsceneHelper),m,null,"Gate");
        Hook(h,typeof(InventoryWideMap),"UpdatePositions",null,"RememberWideMap");
        InstallArchive(h);
        // A sincronização de inimigos e lutas é opcional: se um gancho falhar nesta versão do jogo, o resto do mod continua.
        try{InstallEnemies(h);}catch(Exception e){Diag("ERRO","inimigos.instalacao",e.ToString());Logger.LogWarning("Sincronização de inimigos indisponível: "+e.GetBaseException().Message);}
        DuoRelay.Install(h);
        Logger.LogInfo("Campanha em dupla disponível.");
    }
    static void Hook(Harmony h,Type t,string name,string before,string after){
        var methods=t.GetMethods(F).Where(m=>m.DeclaringType==t && m.Name==name).ToList();if(methods.Count==0)throw new MissingMethodException(t.Name,name);
        foreach(var m in methods)h.Patch(m,before==null?null:new HarmonyMethod(typeof(Dupla),before),after==null?null:new HarmonyMethod(typeof(Dupla),after));
    }
    string LockPath(int index){if(TestIndex(index))return Path.Combine(archiveRoot,"TesteLocal","slot-"+index+".txt");return Path.Combine(Application.persistentDataPath,"XvX-Duplas","slot-"+index+".txt");}
    string Binding(int index){var p=LockPath(index);return File.Exists(p)?File.ReadAllText(p).Trim():"";}
    void Bind(string value){
        var path=LockPath(slot);Directory.CreateDirectory(Path.GetDirectoryName(path));
        if(File.Exists(path)){if(Binding(slot)!=value)throw new IOException("Slot vinculado a outra campanha.");return;}
        string tmp=path+"."+NewId();try{File.WriteAllText(tmp,value);File.Move(tmp,path);}finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    static IDictionary SceneMap(SceneData sd){
        if(sd==null)return null;object col=sd.PersistentBools;
        return (IDictionary)AccessTools.Field(col.GetType(),"scenes").GetValue(col);
    }
    static string Embedded(SceneData sd){
        var map=SceneMap(sd);if(map==null||!map.Contains(Marker))return "";
        var rows=(IDictionary)map[Marker];return rows.Count==1?(string)rows.Keys.Cast<object>().First():"invalid";
    }
    static void WriteRow(SceneData sd,string scene,string key){
        object col=sd.PersistentBools;var set=col.GetType().GetMethod("SetValue");var t=set.GetParameters()[0].ParameterType;var row=Activator.CreateInstance(t);
        t.GetField("ID").SetValue(row,key);t.GetField("SceneName").SetValue(row,scene);t.GetField("Value").SetValue(row,true);set.Invoke(col,new[]{row});
    }
    static string Tag(){return d.pair+"."+d.campaign;}
    const int GroupLimit=4;
    CSteamID[] roster=new CSteamID[0], others=new CSteamID[0];
    string rosterKey="",missingNames="";
    CSteamID[] campaignMembers=new CSteamID[0];
    CSteamID owner,campaignLobby,campaignHost;
    readonly CSteamID[] rosterBuffer=new CSteamID[GroupLimit];
    int readyCount;
    readonly Dictionary<CSteamID,string> pulses=new Dictionary<CSteamID,string>();
    readonly Dictionary<CSteamID,float> pulseTimes=new Dictionary<CSteamID,float>();
    static int CompareSteamIds(CSteamID a,CSteamID b){return a.m_SteamID.CompareTo(b.m_SteamID);}
    static readonly IComparer<CSteamID> SteamOrder=Comparer<CSteamID>.Create(CompareSteamIds);
    bool Identity(){
        if(bot!=null){
            if(rosterKey!="1-2"){
                lobby=default(CSteamID);self=owner=new CSteamID(1UL);peer=new CSteamID(2UL);
                roster=new[]{self,peer};others=new[]{peer};rosterKey="1-2";
            }
            return true;
        }
        if(!room)room=UnityEngine.Object.FindFirstObjectByType(roomType);
        var l=room?(CSteamID)roomId.GetValue(room):default(CSteamID);
        if(l!=lobby){sent.Clear();lobby=l;}
        if(!l.IsValid() || !SteamUser.BLoggedOn())return false;
        int count=SteamMatchmaking.GetNumLobbyMembers(l);
        if(count<2 || count>GroupLimit)return false;
        for(int i=0;i<count;i++)rosterBuffer[i]=SteamMatchmaking.GetLobbyMemberByIndex(l,i);
        Array.Sort(rosterBuffer,0,count,SteamOrder);
        self=SteamUser.GetSteamID();var host=SteamMatchmaking.GetLobbyOwner(l);
        bool local=false,leader=false,changed=roster.Length!=count;
        for(int i=0;i<count;i++){
            var id=rosterBuffer[i];
            if(!id.IsValid() || i>0 && id==rosterBuffer[i-1])return false;
            local|=id==self;leader|=id==host;changed|=i>=roster.Length || roster[i]!=id;
        }
        if(!local || !leader)return false;
        if(changed){
            roster=rosterBuffer.Take(count).ToArray();others=roster.Where(x=>x!=self).ToArray();
            rosterKey=String.Join("-",roster.Select(x=>x.ToString()).ToArray());
        }
        owner=host;
        peer=self==host?others[0]:host;return true;
    }
    bool IdentitySafe(){try{return Identity();}catch(InvalidOperationException){return false;}}
    string Pair(){return rosterKey;}
    string Read(CSteamID who,string key){if(bot!=null)return bot.Read(key);return SteamMatchmaking.GetLobbyMemberData(lobby,who,Prefix+key)??"";}
    string Read(string key){return Read(peer,key);}
    bool Negotiate(){
        var tokens=new List<string>();readyCount=1;
        string hostNonce=Host()?nonce:acceptedOffer.Split('|').Last();
        if(!Id(hostNonce))return false;
        foreach(var id in roster){
            if(id==self){tokens.Add(nonce);continue;}
            var h=Read(id,"hello").Split('|');
            if(h.Length!=2 || h[0]!=mode || !Id(h[1]))continue;
            if(id==owner ? h[1]!=hostNonce : Read(id,"accept18")!=hostNonce+"|"+h[1])continue;
            readyCount++;tokens.Add(h[1]);
        }
        if(tokens.Count!=roster.Length)return false;
        string agreed=Hash(lobby+"|"+pair+"|"+String.Join("|",tokens.ToArray()));
        Send("groupAck18",agreed);
        if(!others.All(id=>Read(id,"groupAck18")==agreed))return false;
        session=agreed;Diag("INFO","grupo.acordo","participantes="+roster.Length);pulses.Clear();pulseTimes.Clear();
        foreach(var id in others)pulseTimes[id]=Time.realtimeSinceStartup;
        return true;
    }
    void ReceivePulses(float now){
        foreach(var id in others){
            string value=Read(id,"pulse"),old;
            if(value.StartsWith(session+"|",StringComparison.Ordinal) && (!pulses.TryGetValue(id,out old) || value!=old)){
                pulses[id]=value;pulseTimes[id]=now;
            }
        }
        seenPulseAt=others.Min(id=>pulseTimes[id]);
    }
    void Send(string key,string value){
        if(bot!=null){bot.Send(key,value);return;}
        string old;if(sent.TryGetValue(key,out old)&&old==value)return;
        SteamMatchmaking.SetLobbyMemberData(lobby,Prefix+key,value);sent[key]=value;
    }
    bool Partner(){return IdentitySafe() && lobby==campaignLobby && owner==campaignHost && Pair()==pair && others.All(id=>Read(id,"groupAck18")==session);}
    bool Allowed(int index){
        string binding=Binding(index);
        if(binding=="")return (!Virtual(index) && !active) || active && slot==index && Partner();
        return active && slot==index && binding==Tag() && Partner();
    }
    static bool ChooseNew(object __instance,MethodBase __originalMethod,bool __0,bool __1){
        return d.Choose(GameManager.instance.profileID,true,__instance,__originalMethod,new object[]{__0,__1});
    }
    static bool ChoosePreloaded(int __0,SaveGameData __1,object __instance,MethodBase __originalMethod){return d.Choose(__0,false,__instance,__originalMethod,new object[]{__0,__1});}
    static bool ChooseLoad(int __0,object __instance,MethodBase __originalMethod){
        return d.Choose(__0,false,__instance,__originalMethod,new object[]{__0});
    }
    bool Choose(int index,bool fresh,object target,MethodBase call,object[] args){
        if(invoking)return true;
        if((bot!=null)!=TestIndex(index))return false;
        if(fresh && !wantedNew && IdentitySafe()){Tell("Use Campanhas em dupla → Nova campanha no menu inicial.");return false;}
        if(!fresh && focusedSlot>=0 && focusedSlot!=index){Tell("Selecione o slot {0} da campanha escolhida.");return false;}
        string binding=Binding(index);
        if(!fresh && args.Length>1 && args[1] is SaveGameData){
            string embedded=Embedded(((SaveGameData)args[1]).sceneData);
            if(embedded!=""){if(binding!="" && binding!=embedded){Tell("O vínculo do slot diverge do save.");return false;}binding=embedded;}
        }
        bool two=IdentitySafe();
        if(!two){if(Virtual(index)||binding!=""||wantedNew||focusedSlot>=0){Tell("Entre em uma sala com a dupla original antes de abrir este slot.");return false;}return true;}
        if(!fresh && binding==""){Tell("Este save é solo. Para jogar em dupla, comecem em slots vazios.");return false;}
        if(fresh && binding!=""){Tell("Esse slot já pertence a uma campanha. Use um slot vazio.");return false;}
        if(!fresh && (!binding.StartsWith(Pair()+".",StringComparison.Ordinal)|| !Id(binding.Substring(binding.LastIndexOf('.')+1)))){Tell("Este save pertence a outra dupla.");return false;}
        if(!Host() && !acceptingOffer){Tell("O anfitrião escolhe a campanha");return false;}
        if(launch!=null){Tell("Aguardando a escolha do outro jogador…");return false;}
        Reset();slot=index;pair=Pair();campaignLobby=lobby;campaignHost=owner;campaignMembers=(CSteamID[])others.Clone();campaign=fresh?"":binding.Substring(binding.LastIndexOf('.')+1);
        mode=fresh?"new-"+args[0]+"-"+args[1]:"load-"+campaign;nonce=NewId();
        launch=delegate{if(fresh && GameManager.instance.profileID!=index)throw new InvalidOperationException("O slot selecionado mudou.");focusedSlot=-1;wantedNew=false;invoking=true;try{call.Invoke(target,args);}finally{invoking=false;}};
        readyCount=1;if(Host())Send("offer18",lobby+"|"+pair+"|"+mode+"|"+nonce);
        stageStart=Time.unscaledTime;Send("hello",mode+"|"+nonce);Tell("Aguardando a dupla escolher a mesma campanha e modo…");expires=Time.realtimeSinceStartup+60;
        return false;
    }
    void Reset(){
        if(bot!=null && !testPage)CloseTest();
        exitArmedUntil=0;
        if(acceptedOffer!="" && lobby.IsValid() && !active){var old=acceptedOffer.Split('|');if(old.Length==4)Send("decline18",old[3]);}
        if(lobby.IsValid()){try{Send("groupAck18","");Send("offer18","");Send("accept18","");Send("hello","");}catch(InvalidOperationException){}}
        heldBattles.Clear();ReleaseBossHold();ResetEnemies("");
        gatesWaiting=0;gateSkip=false;skipBallot="";seenSkips.Clear();sequenceRuns.Clear();
        MenuInput(false);readyCount=0;acceptedOffer=offer="";waitingWorld=false;ResumeClock();ReleaseWorld();launch=null;active=hydrated=enteredWorld=exiting=false;slot=-1;campaign=pair=session=nonce=mode="";occurrences.Clear();
    }
    void Update(){
        if(quitting)return;
        if(bot==null && !duoPage && SceneManager.GetActiveScene().name=="Menu_Title" && Input.GetKeyDown(KeyCode.F8))OpenTest();
        if(BotControlsVisible()){
            if(Input.GetKeyDown(KeyCode.F9))ToggleBotLink();
            if(Input.GetKeyDown(KeyCode.F10))LogBotTraffic();
        }
        UpdateBotCursor();
        UpdatePresenceKeys(Time.realtimeSinceStartup);
        if(active && !exiting && (paused || holdingWorld) && (Input.GetKeyDown(KeyCode.Escape)||Input.GetKeyDown(KeyCode.JoystickButton1)))RequestGameplayExit();
        MenuInput(HasModal() && SceneManager.GetActiveScene().name=="Menu_Title");
        if(offer!="" && (Input.GetKeyDown(KeyCode.Return)||Input.GetKeyDown(KeyCode.JoystickButton0)))ReplyOffer(true);
        else if(offer!="" && (Input.GetKeyDown(KeyCode.Escape)||Input.GetKeyDown(KeyCode.JoystickButton1)))ReplyOffer(false);
        else if(launch!=null && (Input.GetKeyDown(KeyCode.Escape)||Input.GetKeyDown(KeyCode.JoystickButton1)))Reset();
        if(duoPage && pager && !HasModal()){
            if(Input.GetKeyDown(KeyCode.PageUp)||Input.GetKeyDown(KeyCode.JoystickButton4))ChangePage(-1);
            if(Input.GetKeyDown(KeyCode.PageDown)||Input.GetKeyDown(KeyCode.JoystickButton5))ChangePage(1);
        }
        float now=Time.realtimeSinceStartup;if(now<poll)return;poll=now+.2f;
        if(diagWriter!=null && now-diagWindow>=15)FlushDiagnosticCounts(now);
        ReadLanguage();
        TickMenu(now);
        try {
            if(bot!=null)bot.Tick(now);
            WatchHost(now);
            if(launch==null && !active)return;
            if(launch!=null){
                if(now>=expires || !IdentitySafe() || lobby!=campaignLobby || owner!=campaignHost || Pair()!=pair){Reset();Tell("A dupla não confirmou. Confira a sala e selecione o slot novamente.");return;}
                if((Host() && others.Any(id=>Read(id,"decline18")==nonce)) || (!Host() && (acceptedOffer=="" || acceptedOffer!=Read("offer18")))){Reset();Tell("A dupla não confirmou. Confira a sala e selecione o slot novamente.");return;}
                if(!Negotiate())return;
                if(campaign=="")campaign=session;if(!mode.StartsWith("new-"))Bind(Tag());RememberPartner();active=true;seenPulseAt=now;nextPulse=0;
                Diag("INFO","dupla.confirmada","Iniciando a campanha.");
                Action start=launch;launch=null;waitingWorld=true;readyCount=0;worldDeadline=now+120;MenuInput(false);start();Tell("Dupla confirmada. Boa jornada!");return;
            }
            // XvX normally pumps Steam in FixedUpdate, which stops at timeScale zero.
            if(bot==null && Time.timeScale==0 && SteamUser.BLoggedOn())SteamAPI.RunCallbacks();
            if(!GameManager.instance)return;
            if(!GameManager.instance.IsMenuScene())enteredWorld=true;
            else if(enteredWorld){Reset();return;}
            if(exiting)return;
            bool partner=Partner();
            // Se o anfitrião caiu, a Steam passou a sala para outro membro. Quando ele voltar, devolve a liderança.
            if(!partner && bot==null && now>=nextHandback && lobby==campaignLobby && lobby.IsValid() && owner==self && self!=campaignHost){
                nextHandback=now+3;
                for(int i=0;i<SteamMatchmaking.GetNumLobbyMembers(lobby);i++)if(SteamMatchmaking.GetLobbyMemberByIndex(lobby,i)==campaignHost){
                    if(SteamMatchmaking.SetLobbyOwner(lobby,campaignHost))Diag("INFO","sala.lideranca","Liderança devolvida ao anfitrião da campanha.");break;
                }
            }
            // A missing member may rejoin. Only the exact roster can resume this save.
            if((!partner || now-seenPulseAt>8) && lobby==campaignLobby && lobby.IsValid() && SteamUser.BLoggedOn() && Pair()==pair){
                // Reannounce the current handshake if the original peer rejoins the lobby.
                if(now>=nextPulse){sent.Remove("groupAck18");Send("groupAck18",session);}
            }
            if((bot!=null || lobby.IsValid() && SteamUser.BLoggedOn()) && now>=nextPulse){Send("pulse",session+"|"+NewId());nextPulse=now+2;}
            if(partner)ReceivePulses(now);
            if(lobby==campaignLobby && lobby.IsValid() && SteamUser.BLoggedOn() && Pair()==pair && others.Any(id=>Read(id,"left171")==session)){Diag("INFO","dupla.saiu","Parceiro encerrou a sessão.");ExitPair();return;}
            if(waitingWorld && now>=worldDeadline){Diag("AVISO","carga.tempo_esgotado","Prazo para carregamento do grupo encerrado.");ExitPair();return;}
            bool freshSignal=now-seenPulseAt<=(waitingWorld?65:15) && (!paused || seenPulseAt>interrupted);
            if(waitingWorld && partner && freshSignal && !paused){
                if(enteredWorld && hydrated && !GameManager.instance.IsInSceneTransition){
                    if(!holdingWorld && !paused && Time.timeScale>0){worldScale=Time.timeScale;Time.timeScale=0;holdingWorld=true;}
                    Send("world17",session);
                    readyCount=1+others.Count(id=>Read(id,"world17")==session);
                    if(readyCount==roster.Length){if(Host())Send("offer18","");ReleaseWorld();waitingWorld=false;Diag("INFO","dupla.carregada","Todos os mundos prontos.");}
                }

            }
            if(!partner || !freshSignal){
                if(interrupted<0){ReleaseWorld();interrupted=now;oldScale=Time.timeScale;Time.timeScale=0;paused=true;Diag("AVISO","rede.pausa","identidade_confirmada="+partner+" segundos_sem_sinal="+(now-seenPulseAt).ToString("F1"));Logger.LogWarning("Reconexão iniciada. Confirmação da dupla: "+partner+"; segundos desde o último sinal: "+(now-seenPulseAt).ToString("F1"));}
                missingNames=String.Join(" · ",campaignMembers.Where(id=>{
                    float last;return !others.Contains(id) || !pulseTimes.TryGetValue(id,out last) || last<=interrupted;
                }).Select(id=>PeerName(id.ToString())).ToArray());
                if(now-interrupted>=RecoverSeconds){Diag("AVISO","rede.tempo_esgotado","45 segundos aguardando reconexão.");ExitPair();return;}
                Tell("Reconectando à dupla… A campanha está pausada.");return;
            }
            if(interrupted>=0){exitArmedUntil=0;Diag("INFO","rede.restabelecida","segundos_em_pausa="+(now-interrupted).ToString("F1"));ResumeClock();Tell("Dupla reconectada.");}
            if(!waitingWorld && hydrated && enteredWorld && GameManager.instance.IsGameplayScene() && !GameManager.instance.IsInSceneTransition && now>=nextScan){nextScan=now+.6f;SyncWorld();}
        }catch(Exception e){Diag("ERRO","campanha.excecao",e.ToString());Logger.LogError(e);if(active)ExitPair();else {Reset();Tell("Não foi possível preparar o save da dupla.");}}
    }
    void ExitPair(){
        if(exiting)return;
        if(active && lobby.IsValid())try{if(SteamUser.BLoggedOn())Send("left171",session);}catch(InvalidOperationException){}
        exitArmedUntil=0;waitingWorld=false;MenuInput(false);ReleaseBossHold();ResumeClock();ReleaseWorld();exiting=true;Tell("A sessão da dupla terminou. Voltando ao menu.");
        if(GameManager.instance){GameManager.instance.ReturnToMainMenuNoSave();}if(!enteredWorld)Reset();
    }
    static bool GuardNew(GameManager __instance){bool ok=d.Allowed(__instance.profileID) && (d.active || !d.IdentitySafe());if(!ok)d.Tell("Confirme o novo jogo com a dupla no menu.");return ok;}
    static void NewStarted(GameManager __instance){if(d.active && d.slot==__instance.profileID && d.Partner()){d.Bind(Tag());d.hydrated=true;}}
    static bool GuardLoad(int __0){return d.Allowed(__0);}
    static bool GuardRead(int __0,Action<bool> __1){if(d.Allowed(__0))return true;if(__1!=null)__1(false);return false;}
    static bool GuardContinue(GameManager __instance){return d.Allowed(__instance.profileID);}
    static bool GuardData(object __0,int __1,out bool __state){
        __state=false;
        if(!d.Allowed(__1))return false;var data=__0 as SaveGameData;if(data==null)return true;
        string tag=Embedded(data.sceneData);if(tag=="" && !Virtual(__1) && d.Binding(__1)=="" || d.active && d.slot==__1 && tag==Tag() && d.Partner()){__state=true;return true;}
        int previous=d.slot;d.slot=__1;try{if(tag!="" && tag!="invalid" && d.Binding(__1)=="")d.Bind(tag);}finally{d.slot=previous;}d.Tell("Este save requer a dupla original.");return false;
    }
    static void Loaded(object __0,int __1,bool __state){if(__state && __0 is SaveGameData && d.active && d.slot==__1 && d.Allowed(__1))d.hydrated=true;}
    static void Stamp(int __0,SaveGameData __result){if(d.active && d.hydrated && __0==d.slot && __result!=null)WriteRow(__result.sceneData,Marker,Tag());}
    static bool GuardWrite(int __0,Action<bool> __3){if(d.Allowed(__0) && (!d.active||!d.exiting && !d.paused))return true;if(__3!=null)__3(false);return false;}
    static void ClearSlot(int __0,ref Action<bool> __1){var p=d.LockPath(__0);var cb=__1;__1=delegate(bool ok){if(ok){if(File.Exists(p))File.Delete(p);d.displayedBindings.Remove(__0);d.RetireLegacySlot(__0);}if(cb!=null)cb(ok);};}

    static string Encode(string s){return Convert.ToBase64String(Encoding.UTF8.GetBytes(s));}
    int doorCursor;string doorScene="";
    // Cenário compartilhado: qualquer objeto persistente da cena (portas, alavancas, paredes, pontes, atalhos),
    // exceto coletáveis, que pertencem ao inventário de cada jogador.
    static readonly string[] PrivateHints={"pickup","collect","shop","relic","quest","rosary","shard","memento","crest","tool","item"};
    static bool Shareable(PersistentBoolItem o){
        string id=o.GetId();if(String.IsNullOrEmpty(id) || id.Length>120)return false;
        string low=id.ToLowerInvariant();if(PrivateHints.Any(h=>low.Contains(h)))return false;
        foreach(var c in o.GetComponents<Component>()){
            if(c==null)continue;string n=c.GetType().Name;
            if(n.Contains("Pickup") || n.Contains("Collectable") || n.Contains("Shop"))return false;
        }
        return true;
    }
    static readonly MethodInfo BoolOverride=AccessTools.Method(typeof(PersistentBoolItem),"SetValueOverride",new[]{typeof(bool)});
    static readonly MethodInfo GateOpen=typeof(Gate).GetMethod("Open",F,null,Type.EmptyTypes,null);
    // Abre o objeto na frente de quem já está na sala, sem precisar recarregar a cena.
    void OpenLive(PersistentBoolItem obj){
        try{
            if(BoolOverride!=null)BoolOverride.Invoke(obj,new object[]{true});
            var gate=obj.GetComponent<Gate>();if(gate && GateOpen!=null)GateOpen.Invoke(gate,null);
            if(BoolOverride==null){var start=AccessTools.Method(typeof(PersistentBoolItem).BaseType,"Start");if(start!=null)start.Invoke(obj,null);}
            Diag("INFO","cenario.aberto","Objeto aberto pelo grupo.");
        }catch(Exception e){Diag("AVISO","cenario.falha",e.GetBaseException().Message);}
    }
    readonly HashSet<string> liveIds=new HashSet<string>();
    int liveScene=-1;float refreshObjects;PersistentBoolItem[] liveDoors=new PersistentBoolItem[0];
    void SyncWorld(){
        var pd=PlayerData.instance;if(pd==null)return;
        byte[] mask=new byte[(flags.Count+7)/8],remote=new byte[mask.Length];
        foreach(var id in others){
            string bits=Read(id,"flags");if(!bits.StartsWith(session+"|"))continue;
            try{var bytes=Convert.FromBase64String(bits.Substring(33));if(bytes.Length==mask.Length)
                for(int j=0;j<bytes.Length;j++)remote[j]|=bytes[j];
            }catch(FormatException){}
        }
        for(int i=0;i<flags.Count;i++){
            var f=flags[i];if(f==null)continue;bool val=(bool)f.GetValue(pd);
            if(!val && remote!=null && remote.Length==mask.Length && (remote[i/8]&(1<<(i%8)))!=0){pd.SetBool(f.Name,true);val=true;}
            if(val)mask[i/8]|=(byte)(1<<(i%8));
        }
        Send("flags",session+"|"+Convert.ToBase64String(mask));
        var scene=SceneManager.GetActiveScene().name;var map=SceneMap(SceneData.instance);if(map==null)return;
        string key="door"+Hash(scene).Substring(0,12);
        if(liveScene!=SceneManager.GetActiveScene().handle || Time.realtimeSinceStartup>=refreshObjects){
            liveScene=SceneManager.GetActiveScene().handle;refreshObjects=Time.realtimeSinceStartup+5;
            liveDoors=UnityEngine.Object.FindObjectsByType<PersistentBoolItem>(FindObjectsSortMode.None).Where(o=>o.gameObject.scene.handle==liveScene && !o.GetIsSemiPersistent() && Shareable(o)).ToArray();
            liveIds.Clear();foreach(var o in liveDoors)liveIds.Add(o.GetId());
        }
        foreach(var obj in liveDoors){
            if(!obj || !obj.isActiveAndEnabled || !obj.GetCurrentValue())continue;
            var known=map[scene] as IDictionary;var item=known==null?null:known[obj.GetId()];
            if(item==null || !(bool)item.GetType().GetField("Value").GetValue(item))WriteRow(SceneData.instance,scene,obj.GetId());
        }
        var table=map[scene] as IDictionary;
        foreach(var sender in others){string incoming=Read(sender,key);
        if(incoming.StartsWith(session+"|")){
            foreach(var encoded in incoming.Substring(33).Split(',')){if(encoded.Length==0||encoded.Length>640)continue;
                string id;try{id=Encoding.UTF8.GetString(Convert.FromBase64String(encoded));}catch(FormatException){continue;}
                if(!liveIds.Contains(id))continue;object item=table==null?null:table[id];
                if(item==null || !(bool)item.GetType().GetField("Value").GetValue(item)){
                    WriteRow(SceneData.instance,scene,id);
                    foreach(var obj in liveDoors)if(obj && obj.GetId()==id && !obj.GetCurrentValue())OpenLive(obj);
                }
            }
        }
        }
        table=map[scene] as IDictionary;var ids=new List<string>();
        if(table!=null)foreach(DictionaryEntry e in table){string id=e.Key as string;object item=e.Value;
            if(id!=null && liveIds.Contains(id) && !(bool)item.GetType().GetField("IsSemiPersistent").GetValue(item) && (bool)item.GetType().GetField("Value").GetValue(item))ids.Add(Encode(id));}
        ids.Sort(StringComparer.Ordinal);
        if(scene!=doorScene || doorCursor>=ids.Count){doorScene=scene;doorCursor=0;}
        var pageData=new StringBuilder();
        while(doorCursor<ids.Count){
            string id=ids[doorCursor];if(pageData.Length+id.Length+1>7300)break;
            if(pageData.Length>0)pageData.Append(',');
            pageData.Append(id);doorCursor++;
        }
        Send(key,session+"|"+pageData.ToString());
    }
    static void Gate(Component __instance,MethodBase __originalMethod,ref IEnumerator __result){
        if(!d.active||__result==null)return;
        string path="";for(Transform t=__instance.transform;t!=null;t=t.parent)path="/"+t.name+(t.parent?"["+t.GetSiblingIndex()+"]":"")+path;
        string sequence=Hash(__instance.gameObject.scene.name+path+__originalMethod.DeclaringType.FullName);
        if(__originalMethod.Name=="Skip"){
            // Pular é uma votação: só pula quando todos na mesma cena votarem.
            int run;d.sequenceRuns.TryGetValue(sequence,out run);
            __result=d.SkipVote(__result,__instance,sequence.Substring(0,16)+"."+run,d.session);return;
        }
        string key=Hash(__instance.gameObject.scene.name+path+__originalMethod.DeclaringType.FullName+"."+__originalMethod.Name);
        int n;d.occurrences.TryGetValue(key,out n);d.occurrences[key]=++n;d.sequenceRuns[sequence]=n;
        __result=d.WaitForBoth(__result,__instance,key,n,d.session);
    }
    // Uma cutscene espera no máximo isto pelos jogadores da mesma cena (pausas de rede não contam).
    const float GateWait=25f;
    readonly Dictionary<string,int> sequenceRuns=new Dictionary<string,int>();
    // Parceiros cujo último relatório de posição está nesta cena. Funciona para 2 a 4 jogadores.
    CSteamID[] InScene(string scene){
        return others.Where(id=>{var f=Read(id,"map").Split('|');return f.Length>=3 && f[0]==session && f[2]==scene;}).ToArray();
    }
    // Quem propõe o horário de início: o menor SteamID entre os presentes, então não depende do anfitrião estar ali.
    CSteamID Leader(CSteamID[] group){var leader=self;foreach(var id in group)if(id.m_SteamID<leader.m_SteamID)leader=id;return leader;}
    string skipBallot="";int skipVoters,skipTotal;
    readonly Dictionary<CSteamID,string> seenSkips=new Dictionary<CSteamID,string>();
    IEnumerator SkipVote(IEnumerator original,Component sequenceOwner,string sequence,string current){
        string scene=sequenceOwner.gameObject.scene.name,ballot=current+"|"+sequence;
        if(skipBallot==ballot){var again=original as IDisposable;if(again!=null)again.Dispose();yield break;} // voto já registrado
        skipBallot=ballot;bool passed=false;int shown=-1;float nextCheck=0;
        try{
            while(active && !exiting && session==current && sequenceOwner){
                float clock=Time.realtimeSinceStartup;
                if(paused || waitingWorld || clock<nextCheck){yield return null;continue;}
                nextCheck=clock+.2f;
                Send("skip",ballot);
                var group=InScene(scene);
                skipTotal=group.Length+1;skipVoters=1+group.Count(id=>Read(id,"skip")==ballot);
                if(skipVoters>=skipTotal){passed=true;break;}
                if(skipVoters!=shown){shown=skipVoters;Tell(String.Format(L("Pular cena: {0}/{1} votos"),skipVoters,skipTotal));}
                yield return null;
            }
            if(!passed)yield break;
            Diag("INFO","sequencia.pulada","votos="+skipVoters+"/"+skipTotal);
            while(active && !exiting && current==session && sequenceOwner){
                if(paused || waitingWorld){yield return null;continue;}
                if(!original.MoveNext())break;
                yield return original.Current;
            }
        }finally{
            // O voto aprovado fica publicado para quem ainda não leu; um voto abandonado é retirado.
            if(skipBallot==ballot){skipBallot="";if(!passed)try{Send("skip","");}catch(InvalidOperationException){}}
            var disposable=original as IDisposable;if(disposable!=null)disposable.Dispose();
        }
    }
    // Avisa quem ainda está assistindo que alguém votou para pular.
    void ReceiveSkipVotes(){
        foreach(var id in others){
            string value=Read(id,"skip"),old;
            bool known=seenSkips.TryGetValue(id,out old);seenSkips[id]=value;
            if(!known || value==old || value=="" || value==skipBallot || !value.StartsWith(session+"|",StringComparison.Ordinal))continue;
            Tell(String.Format(L("{0} votou para pular a cena"),bot!=null?"Bot":PeerName(id.ToString())));
        }
    }
    int gatesWaiting;float gateSince;bool gateSkip;
    bool GateSkipVisible(){return (gatesWaiting>0 || FightWaiting()) && active && !paused && !exiting && Time.realtimeSinceStartup-gateSince>3;}
    IEnumerator WaitForBoth(IEnumerator original,Component sequenceOwner,string key,int count,string current){
        string channel="v"+key.Substring(0,16),ticket=current+"."+count;
        uint start=0;float last=-10,nextCheck=0,waited=0;const string gateNotice="Aguardando a dupla chegar à mesma sequência…";
        string scene=sequenceOwner.gameObject.scene.name;bool counted=true;
        if(gatesWaiting++==0){gateSince=Time.realtimeSinceStartup;gateSkip=false;}
        try{
            while(active && !exiting && session==current && sequenceOwner){
                float clock=Time.realtimeSinceStartup;
                if(paused || waitingWorld){yield return null;continue;}
                waited+=Time.unscaledDeltaTime;
                if(gateSkip || waited>=GateWait){
                    Diag("AVISO","sequencia.solo","segundos="+waited.ToString("F1")+" manual="+gateSkip);
                    Tell("Sequência liberada sem o grupo.");break;
                }
                if(clock<nextCheck){yield return null;continue;}
                nextCheck=clock+.2f;
                if(!Partner()){yield return null;continue;}
                Send(channel,ticket+"|"+start);
                // Só espera quem está nesta cena. Um parceiro em outra área não segura a cutscene.
                var group=InScene(scene);
                if(group.Length==0){if(waited>1.5f)break;yield return null;continue;}
                var votes=group.Select(id=>Read(id,channel)).ToArray();
                if(votes.All(v=>v.StartsWith(ticket+"|",StringComparison.Ordinal))){
                    uint now=bot!=null?(uint)Time.realtimeSinceStartup:SteamUtils.GetServerRealTime();
                    var leader=Leader(group);
                    if(leader==self){if(start==0)start=now+3;}
                    else{var leaderVote=Read(leader,channel).Split('|');uint proposal;
                        if(leaderVote.Length==2 && leaderVote[0]==ticket && UInt32.TryParse(leaderVote[1],out proposal))start=proposal;}
                    Send(channel,ticket+"|"+start);
                    if(start!=0 && votes.All(v=>v==ticket+"|"+start) && now>=start)break;
                }
                if(Time.realtimeSinceStartup-last>4){Tell(gateNotice);last=Time.realtimeSinceStartup;}
                yield return null;
            }
            if(notice==gateNotice)expires=0;
            counted=false;if(--gatesWaiting<=0){gatesWaiting=0;gateSkip=false;}
            while(active && !exiting && current==session && sequenceOwner){
                if(paused || waitingWorld){yield return null;continue;}
                if(!original.MoveNext())break;
                yield return original.Current;
            }
        }finally{
            if(counted && --gatesWaiting<=0){gatesWaiting=0;gateSkip=false;}
            var disposable=original as IDisposable;if(disposable!=null)disposable.Dispose();
        }
    }
}
