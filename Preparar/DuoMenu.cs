using System;
using System.IO;
using HarmonyLib;
using System.Reflection;
using System.Reflection.Emit;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using BepInEx;
using Steamworks;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using UnityEngine.EventSystems;

public sealed partial class Dupla {
    GameObject entry;
    MenuButton startRow;
    Text modelText,profileTitle;
    string originalTitle;
    bool duoPage,openingDuoSlots,wantedNew;
    int focusedSlot=-1;
    float menuTick;
    readonly Dictionary<SaveSlotButton,Text> captions=new Dictionary<SaveSlotButton,Text>();
    readonly Dictionary<int,string> displayedBindings=new Dictionary<int,string>();
    readonly Dictionary<Text,string> originalEmpty=new Dictionary<Text,string>();
    readonly Dictionary<Text,bool> nativeEmptyVisibility=new Dictionary<Text,bool>();
    static void ProfileMenuOpening(){
        if(!d.openingDuoSlots){d.LeavePage();d.wantedNew=false;d.focusedSlot=-1;}
    }
    readonly Dictionary<string,string> names=new Dictionary<string,string>();
    void RememberPartner(){
        if(bot!=null)return;
        foreach(var member in others)try{
            var p=Path.Combine(Path.GetDirectoryName(LockPath(slot)),"steam-"+member.m_SteamID+".name");
            string name=SteamFriends.GetFriendPersonaName(member);
            if(!String.IsNullOrWhiteSpace(name)){names[member.ToString()]=name;File.WriteAllText(p,name);}
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    string PeerName(string number){
        if(bot!=null && number=="2")return "Bot";
        string result;if(names.TryGetValue(number,out result))return result;
        var path=Path.Combine(Path.GetDirectoryName(LockPath(0)),"steam-"+number+".name");
        try{if(File.Exists(path)){result=File.ReadAllText(path);names[number]=result;return result;}}catch(IOException){}catch(UnauthorizedAccessException){}
        ulong id;if(UInt64.TryParse(number,out id)){try{result=SteamFriends.GetFriendPersonaName(new CSteamID(id));if(!String.IsNullOrWhiteSpace(result)&&result!="[unknown]")return result;}catch(InvalidOperationException){}}
        return "Steam "+number;
    }
    MenuButton CopyRow(Transform parent,string caption,Action activate){
        var copy=UnityEngine.Object.Instantiate(startRow,parent,false);
        copy.name="Dupla • "+caption;
        foreach(var loc in copy.GetComponentsInChildren<AutoLocalizeTextUI>(true))loc.enabled=false;
        foreach(var trigger in copy.GetComponentsInChildren<EventTrigger>(true))trigger.triggers.Clear();
        foreach(var label in copy.GetComponentsInChildren<Text>(true))if(label.text==modelText.text || label==copy.GetComponentInChildren<Text>(true))label.text=caption;
        copy.OnSubmitPressed=new UnityEngine.Events.UnityEvent();
        copy.OnSubmitPressed.AddListener(delegate{activate();});
        return copy;
    }
    void InsertEntry(){
        var parent=startRow.transform.parent;var start=(RectTransform)startRow.transform;
        var rows=parent.GetComponentsInChildren<MenuButton>(true).Where(b=>b.transform.parent==parent && b!=startRow && b.isActiveAndEnabled).ToArray();
        var below=rows.Where(b=>((RectTransform)b.transform).localPosition.y<start.localPosition.y-1)
                      .OrderByDescending(b=>b.transform.localPosition.y).FirstOrDefault();
        var next=startRow.navigation.selectOnDown;
        var button=CopyRow(parent,L("Campanhas em dupla"),OpenMenu);entry=button.gameObject;
        entry.transform.SetSiblingIndex(start.GetSiblingIndex()+1);
        var layout=parent.GetComponent<LayoutGroup>();var r=(RectTransform)entry.transform;
        if(layout && layout.isActiveAndEnabled)LayoutRebuilder.MarkLayoutForRebuild((RectTransform)parent);
        else {
            float spacing=below?start.localPosition.y-below.transform.localPosition.y:Mathf.Max(44,start.rect.height);
            foreach(var row in rows)if(row.transform.localPosition.y<start.localPosition.y-1){
                var pos=(RectTransform)row.transform;pos.anchoredPosition-=Vector2.up*spacing;
            }
            r.anchoredPosition=start.anchoredPosition-Vector2.up*spacing;
        }
        if(startRow.navigation.mode==Navigation.Mode.Explicit){
            var a=startRow.navigation;var n=button.navigation;n.selectOnUp=startRow;n.selectOnDown=next?next:below;
            button.navigation=n;a.selectOnDown=button;startRow.navigation=a;
            if(n.selectOnDown){var down=n.selectOnDown.navigation;down.selectOnUp=button;n.selectOnDown.navigation=down;}
        }
    }
    void OpenMenu(){
        LeavePage();PrepareCatalogue();
        duoPage=true;wantedNew=true;focusedSlot=-1;openingDuoSlots=true;
        try{LoadCards(false);UIManager.instance.UIGoToProfileMenu();}finally{openingDuoSlots=false;}
    }
    void LeavePage(){
        testPage=false;if(bot!=null && !active && launch==null)CloseTest();
        bool restore=duoPage;duoPage=false;
        if(pager){pager.SetActive(false);Destroy(pager);pager=null;}
        if(restore && GameManager.instance && UIManager.instance)LoadCards(false);
        if(profileTitle)profileTitle.text=originalTitle;
        profileTitle=null;
        foreach(var item in originalEmpty)if(item.Key)item.Key.text=item.Value;
        originalEmpty.Clear();
        foreach(var item in nativeEmptyVisibility)if(item.Key)item.Key.enabled=item.Value;
        nativeEmptyVisibility.Clear();
        foreach(var caption in captions.Values)if(caption){var band=caption.transform.parent.gameObject;band.SetActive(false);Destroy(band);}
        captions.Clear();displayedBindings.Clear();
    }
    static void ReturnFromProfiles(){d.LeavePage();d.wantedNew=false;d.focusedSlot=-1;}
    void TickMenu(float now){
        if(now<menuTick)return;menuTick=now+.3f;
        if(news && (!startRow || !startRow.isActiveAndEnabled || duoPage || active || SceneManager.GetActiveScene().name!="Menu_Title"))news.SetActive(false);
        if(active || SceneManager.GetActiveScene().name!="Menu_Title"){if(duoPage)LeavePage();return;}
        var ui=UIManager.instance;if(!ui)return;
        if(duoPage && ui.saveProfileScreen && ui.saveProfileScreen.gameObject.activeInHierarchy &&
            ui.saveProfileScreen.alpha>.05f){UpdateProfiles(ui);return;}
        if(!entry && ui.mainMenuButtons && ui.mainMenuButtons.startButton && ui.mainMenuButtons.startButton.gameObject.activeInHierarchy){
            startRow=ui.mainMenuButtons.startButton;modelText=startRow.GetComponentInChildren<Text>(true);
            if(modelText)InsertEntry();
        }
        if(entry && startRow)RefreshTitle();
    }
    string PartnerOnCard(string tag){
        var halves=tag.Split('.');if(halves.Length!=2 || !Id(halves[1]))return L("Vínculo indisponível");
        var ids=halves[0].Split('-');if(ids.Length<2 || ids.Length>GroupLimit)return L("Vínculo indisponível");
        string me=self.ToString();
        try{if(bot==null && SteamUser.BLoggedOn())me=SteamUser.GetSteamID().ToString();}catch(InvalidOperationException){}
        return String.Join(" · ",ids.Where(id=>id!=me).Select(PeerName).ToArray());
    }
    Text CardCaption(SaveSlotButton card){
        Text text;if(captions.TryGetValue(card,out text) && text)return text;
        // Place the partner name between the inventory and location panels.
        var band=new GameObject("Dupla • parceiro",typeof(RectTransform),typeof(CanvasRenderer),typeof(Image));
        var r=(RectTransform)band.transform;r.SetParent(card.transform,false);
        r.anchorMin=new Vector2(.07f,.37f);r.anchorMax=new Vector2(.93f,.54f);r.offsetMin=r.offsetMax=Vector2.zero;
        var shade=band.GetComponent<Image>();shade.raycastTarget=false;shade.color=new Color(.02f,.025f,.04f,.68f);
        var child=new GameObject("Nome",typeof(RectTransform),typeof(CanvasRenderer),typeof(Text));var label=(RectTransform)child.transform;
        label.SetParent(r,false);label.anchorMin=Vector2.zero;label.anchorMax=Vector2.one;label.offsetMin=new Vector2(5,1);label.offsetMax=new Vector2(-5,-1);
        text=child.GetComponent<Text>();text.font=modelText.font;text.fontStyle=modelText.fontStyle;text.material=modelText.material;
        text.lineSpacing=1.18f;text.alignment=TextAnchor.MiddleCenter;text.supportRichText=false;text.raycastTarget=false;text.resizeTextForBestFit=true;
        text.resizeTextMinSize=10;text.resizeTextMaxSize=Mathf.Clamp(modelText.fontSize-4,16,23);text.fontSize=text.resizeTextMaxSize;
        captions[card]=text;return text;
    }
    Button groupInvite;
    void UpdateProfiles(UIManager ui){
        if(!profileTitle && ui.saveProfileTitle){
            profileTitle=ui.saveProfileTitle.GetComponentInChildren<Text>(true);
            if(profileTitle)originalTitle=profileTitle.text;
        }
        if(profileTitle)profileTitle.text=L(testPage?"Teste local com bot":"Campanhas em dupla");
        ShowPager(ui);bool together=IdentitySafe();string pairHere=together?Pair():"";
        if(pager && !groupInvite){
            var invite=PagerLabel(pager.transform,"Convidar",0,1);
            var r=invite.rectTransform;r.anchorMin=new Vector2(-.42f,0);r.anchorMax=new Vector2(-.02f,1);
            groupInvite=invite.gameObject.AddComponent<Button>();groupInvite.targetGraphic=invite;
            groupInvite.onClick.AddListener(delegate{if(lobby.IsValid())SteamFriends.ActivateGameOverlayInviteDialog(lobby);});
        }
        if(groupInvite){groupInvite.GetComponent<Text>().text=L("Convidar");groupInvite.gameObject.SetActive(lobby.IsValid() && !HasModal() && SteamMatchmaking.GetNumLobbyMembers(lobby)<GroupLimit);}
        foreach(var card in ui.saveProfileScreen.GetComponentsInChildren<SaveSlotButton>(false)){
            string tag;int index=card.SaveSlotIndex;string state=card.saveFileState.ToString();
            if(!displayedBindings.TryGetValue(index,out tag)){tag=Binding(index);displayedBindings[index]=tag;}
            int ordinal=catalogue.IndexOf(index)+1;
            if(card.slotNumberText && ordinal>0){
                var number=card.slotNumberText.GetComponentInChildren<Text>(true);
                if(number){if(!originalEmpty.ContainsKey(number))originalEmpty[number]=number.text;number.text=ordinal+".";}
            }
            bool empty=state=="Empty";
            if(empty && card.newGameText){
                foreach(var native in card.newGameText.GetComponentsInChildren<Text>(true)){
                    if(!nativeEmptyVisibility.ContainsKey(native))nativeEmptyVisibility[native]=native.enabled;
                    native.enabled=false;
                }
            }
            Text label;
            if(!empty && state!="LoadedStats"){
                if(captions.TryGetValue(card,out label) && label)label.transform.parent.gameObject.SetActive(false);
                continue;
            }
            label=CardCaption(card);
            var band=(RectTransform)label.transform.parent;
            band.gameObject.SetActive(true);
            band.anchorMin=new Vector2(.075f,empty?.35f:.23f);
            band.anchorMax=new Vector2(.925f,empty?.65f:.40f);
            band.GetComponent<Image>().color=new Color(.035f,.044f,.060f,empty?0:.56f);
            string value;
            if(empty){
                value=tag!=""?L("Arquivo da campanha ausente"):together?(Host()?L("Nova dupla"):L("Aguardando confirmação")):lobby.IsValid()?L("Convidar"):L("Criar sala");
            }else{
                value=tag.Length==0?L("Vínculo indisponível"):PartnerOnCard(tag)+"\n"+(together && tag.StartsWith(pairHere+".",StringComparison.Ordinal)?L("Dupla conectada"):L("Dupla ausente"));
            }
            if(label.text!=value)label.text=value;
        }
    }
    static bool SubmitProfile(SaveSlotButton __instance){
        if(!d.duoPage)return true;
        if(d.HasModal() || Time.unscaledTime<d.navigationAfter)return false;
        var state=__instance.saveFileState.ToString();
        if(state=="NotStarted" || state=="OperationInProgress")return false;
        if(state!="Empty" && state!="LoadedStats")return true;
        string tag=d.Binding(__instance.SaveSlotIndex);
        if(state=="Empty" && tag!=""){d.Tell("Arquivo da campanha ausente");return false;}
        if(state=="Empty" && !Virtual(__instance.SaveSlotIndex)){d.Tell("Use um espaço livre da campanha em dupla.");return false;}
        if(state=="LoadedStats" && tag==""){d.Tell("Este perfil é solo. Escolha um espaço vazio para criar uma campanha.");return false;}
        if(!d.IdentitySafe()){
            if(d.lobby.IsValid() && SteamMatchmaking.GetNumLobbyMembers(d.lobby)>GroupLimit){d.Tell("Campanhas para 2 a 4 jogadores");return false;}
            if(d.lobby.IsValid()){SteamFriends.ActivateGameOverlayInviteDialog(d.lobby);d.Tell("Convide o parceiro da campanha.");}
            else if(d.room){d.roomType.GetMethod("CreateRoom",F).Invoke(d.room,null);d.Tell("Após criar a sala, selecione o cartão para convidar seu parceiro.");}
            else d.Tell("Aguarde a conexão com a Steam.");
            return false;
        }
        if(!d.Host()){d.Tell("O anfitrião escolhe a campanha");return false;}
        if(tag!="" && !tag.StartsWith(d.Pair()+".",StringComparison.Ordinal)){d.Tell("Este perfil pertence a outra dupla.");return false;}
        d.wantedNew=state=="Empty";d.focusedSlot=__instance.SaveSlotIndex;return true;
    }
    static readonly Dictionary<string,string[]> words=new Dictionary<string,string[]>(StringComparer.Ordinal){
        {"Campanhas em dupla",new string[]{"Campanhas cooperativas","Co-op campaigns","Campagnes coopératives","Campagne cooperative","Koop-Kampagnen","Campañas cooperativas","協力キャンペーン","협동 캠페인","Совместные кампании","合作战役","合作戰役"}},
        {"Correção na instalação e na atualização da campanha",new string[]{"Correção na instalação e na atualização da campanha","Fixed campaign installation and updates","Installation et mise à jour de la campagne corrigées","Corretta l’installazione e l’aggiornamento della campagna","Installation und Aktualisierung der Kampagne korrigiert","Corregidas la instalación y la actualización de la campaña","キャンペーンのインストールと更新を修正","캠페인 설치 및 업데이트 오류 수정","Исправлены установка и обновление кампании","修复战役安装和更新问题","修正戰役安裝與更新問題"}},
        {"Arquivo da campanha ausente",new string[]{"Arquivo da campanha ausente","Campaign file missing","Fichier de campagne manquant","File della campagna mancante","Kampagnendatei fehlt","Falta el archivo de campaña","キャンペーンファイルがありません","캠페인 파일 없음","Файл кампании отсутствует","缺少战役文件","缺少戰役檔案"}},
        {"Cartões vazios exibem uma única ação. O nome do grupo fica abaixo do inventário.",new string[]{"Cartões vazios exibem uma única ação. O nome do grupo fica abaixo do inventário.","Empty slots show one action. Group names appear below the inventory.","Les cases vides affichent une action. Les noms du groupe figurent sous l’inventaire.","Gli slot vuoti mostrano una sola azione. I nomi sono sotto l’inventario.","Leere Plätze zeigen eine Aktion. Gruppennamen stehen unter dem Inventar.","Las ranuras vacías muestran una acción. Los nombres quedan bajo el inventario.","空きスロットには操作を1つ表示。仲間の名前は持ち物の下に表示されます。","빈 슬롯에는 동작 하나만 표시됩니다. 동료 이름은 소지품 아래에 표시됩니다.","В пустой ячейке одно действие. Имена участников видны под инвентарём.","空栏位只显示一个操作。队友名字位于物品栏下方。","空欄位只顯示一個操作。隊友名字位於物品欄下方。"}},
        {"Se faltar o arquivo de uma campanha vinculada, o cartão avisa e bloqueia a criação nesse espaço.",new string[]{"Se faltar o arquivo de uma campanha vinculada, o cartão avisa e bloqueia a criação nesse espaço.","If a linked campaign file is missing, its slot explains why you cannot start a new game there.","Si le fichier d’une campagne liée manque, sa case le signale et empêche toute nouvelle partie à cet emplacement.","Se manca il file di una campagna collegata, lo slot lo segnala e impedisce di iniziarvi una nuova partita.","Fehlt eine verknüpfte Kampagnendatei, zeigt der Platz einen Hinweis und sperrt dort neue Spiele.","Si falta el archivo de una campaña vinculada, la ranura avisa y bloquea la creación en ese espacio.","リンク済みのキャンペーンファイルがない場合は警告を表示し、そのスロットでの新規作成を防ぎます。","연결된 캠페인 파일이 없으면 슬롯에 안내가 표시되고 그 자리에 새 게임을 만들 수 없습니다.","Если файл привязанной кампании отсутствует, ячейка сообщает об этом и блокирует создание новой игры на её месте.","已关联的战役文件缺失时，栏位会提示并阻止在该位置创建新游戏。","已關聯的戰役檔案遺失時，欄位會提示並阻止在該位置建立新遊戲。"}},
        {"Teste local com bot",new string[]{"Teste local com bot","Local bot test","Test local avec bot","Test locale con bot","Lokaler Bot-Test","Prueba local con bot","ローカルBotテスト","로컬 봇 테스트","Локальный тест с ботом","本地机器人测试","本機機器人測試"}},
        {"Saia da sala antes do teste",new string[]{"Saia da sala antes do teste","Leave the lobby before testing","Quittez le salon avant le test","Esci dalla sala prima del test","Verlasse zuerst die Lobby","Sal de la sala antes de la prueba","ロビーから退出してください","먼저 로비에서 나가세요","Перед тестом выйдите из лобби","请先离开大厅","請先離開大廳"}},
        {"Teste local indisponível",new string[]{"Teste local indisponível","Local test unavailable","Test local indisponible","Test locale non disponibile","Lokaler Test nicht verfügbar","Prueba local no disponible","テストを開始できません","로컬 테스트 사용 불가","Локальный тест недоступен","本地测试不可用","本機測試無法使用"}},
        {"Bot desconectado (F9)",new string[]{"Bot desconectado (F9)","Bot disconnected (F9)","Bot déconnecté (F9)","Bot disconnesso (F9)","Bot getrennt (F9)","Bot desconectado (F9)","Bot切断 (F9)","봇 연결 끊김 (F9)","Бот отключён (F9)","机器人已断开 (F9)","機器人已中斷 (F9)"}},
        {"Bot reconectado",new string[]{"Bot reconectado","Bot reconnected","Bot reconnecté","Bot riconnesso","Bot wieder verbunden","Bot reconectado","Bot再接続","봇 재연결됨","Бот снова подключён","机器人已重连","機器人已重新連線"}},
        {"Diagnóstico do bot gravado",new string[]{"Diagnóstico do bot gravado","Bot diagnostics logged","Diagnostic du bot enregistré","Diagnostica del bot registrata","Bot-Diagnose protokolliert","Diagnóstico del bot registrado","Bot診断を記録しました","봇 진단 기록됨","Диагностика бота записана","已记录机器人诊断","已記錄機器人診斷"}},
        {"F8 abre quatro saves de teste. O bot confirma a campanha e envia sua posição no mapa.",new string[]{"F8 abre quatro saves de teste. O bot confirma a campanha e envia sua posição no mapa.","F8 opens four test slots. The bot confirms the campaign and sends its map position.","F8 ouvre quatre emplacements de test. Le bot confirme la campagne et envoie sa position.","F8 apre quattro slot di prova. Il bot conferma e invia la posizione sulla mappa.","F8 öffnet vier Testplätze. Der Bot bestätigt die Kampagne und sendet seine Kartenposition.","F8 abre cuatro ranuras de prueba. El bot confirma y envía su posición en el mapa.","F8でテスト用スロットを開きます。Botが参加を承認して位置を送信します。","F8로 테스트 슬롯을 열면 봇이 참여를 확인하고 지도 위치를 보냅니다.","F8 открывает четыре тестовые ячейки. Бот подтверждает участие и передаёт позицию.","F8 打开四个测试栏位。机器人确认加入并发送地图位置。","F8 開啟四個測試欄位。機器人確認加入並傳送地圖位置。"}},
        {"F9 interrompe ou restaura a conexão do bot. F10 registra o tráfego no log.",new string[]{"F9 interrompe ou restaura a conexão do bot. F10 registra o tráfego no log.","F9 disconnects or reconnects the bot. F10 logs traffic counters.","F9 coupe ou rétablit la connexion. F10 enregistre les compteurs de trafic.","F9 disconnette o riconnette il bot. F10 registra il traffico.","F9 trennt oder verbindet den Bot. F10 protokolliert den Datenverkehr.","F9 desconecta o reconecta al bot. F10 registra el tráfico.","F9で通信の切断・再開、F10で通信記録を保存します。","F9로 연결을 끊거나 복구합니다. F10으로 통신량을 기록합니다.","F9 отключает и подключает бота. F10 записывает счётчики трафика.","F9 可断开或恢复连接。F10 记录流量。","F9 可中斷或恢復連線。F10 記錄流量。"}},
        {"Desconectar bot",new string[]{"Desconectar bot","Disconnect bot","Déconnecter le bot","Disconnetti bot","Bot trennen","Desconectar bot","Botを切断","봇 연결 끊기","Отключить бота","断开机器人","中斷機器人連線"}},
        {"Reconectar bot",new string[]{"Reconectar bot","Reconnect bot","Reconnecter le bot","Riconnetti bot","Bot verbinden","Reconectar bot","Botを再接続","봇 다시 연결","Подключить бота","重新连接机器人","重新連接機器人"}},
        {"Registrar diagnóstico",new string[]{"Registrar diagnóstico","Log diagnostics","Enregistrer le diagnostic","Registra diagnostica","Diagnose protokollieren","Registrar diagnóstico","診断を記録","진단 기록","Записать диагностику","记录诊断","記錄診斷"}},
        {"Bot desconectado",new string[]{"Bot desconectado","Bot disconnected","Bot déconnecté","Bot disconnesso","Bot getrennt","Bot desconectado","Bot切断","봇 연결 끊김","Бот отключён","机器人已断开","機器人已中斷"}},
        {"Abra um save de teste pelo botão abaixo. Durante a partida, use o mouse para simular uma queda, reconectar o bot ou registrar o tráfego.",new string[]{"Abra um save de teste pelo botão abaixo. Durante a partida, use o mouse para simular uma queda, reconectar o bot ou registrar o tráfego.","Open a test slot with the button below. During play, use the mouse to disconnect the bot, reconnect it or log traffic.","Le bouton ci-dessous ouvre les sauvegardes de test. En jeu, utilisez la souris pour déconnecter le bot, le reconnecter ou enregistrer le trafic.","Apri uno slot di prova col pulsante qui sotto. In gioco usa il mouse per scollegare il bot, ricollegarlo o registrare il traffico.","Öffne über die Schaltfläche unten einen Testplatz. Im Spiel kannst du den Bot per Maus trennen, verbinden oder den Verkehr protokollieren.","Abre una ranura de prueba con el botón de abajo. Durante la partida, usa el ratón para desconectar al bot, reconectarlo o registrar el tráfico.","下のボタンからテストスロットを開けます。プレイ中はマウスでBotの切断、再接続、通信の記録ができます。","아래 버튼으로 테스트 슬롯을 여세요. 플레이 중 마우스로 봇 연결을 끊거나 복구하고 통신량을 기록할 수 있습니다.","Кнопка ниже открывает тестовые ячейки. Во время игры мышью можно отключить бота, подключить его или записать данные об обмене.","点击下方按钮打开测试存档。游戏中可用鼠标断开或恢复机器人连接，也可记录流量。","點擊下方按鈕開啟測試存檔。遊戲中可用滑鼠中斷或恢復機器人連線，也可記錄流量。"}},
        {"O bot e o parceiro na mesma sala usam o visual da Hornet. Se o avatar remoto falhar, a Hornet aparece na posição recebida.",new string[]{"O bot e o parceiro na mesma sala usam o visual da Hornet. Se o avatar remoto falhar, a Hornet aparece na posição recebida.","The bot and partners in the same room use Hornet’s appearance. If the remote avatar fails, Hornet appears at the reported position.","Le bot et les partenaires dans la même salle prennent l’apparence de Hornet, même si l’avatar distant disparaît.","Il bot e i compagni nella stessa stanza hanno l’aspetto di Hornet anche se manca l’avatar remoto.","Bot und Partner im selben Raum erscheinen als Hornet, auch wenn der entfernte Avatar ausfällt.","El bot y los compañeros de la misma sala aparecen como Hornet incluso si falla el avatar remoto.","同じ部屋のBotと仲間はホーネットの姿で表示されます。","같은 방의 봇과 동료는 호넷의 모습으로 표시됩니다.","Бот и напарники в одной комнате выглядят как Хорнет, даже если удалённый аватар пропал.","同房间的机器人和队友均以黄蜂女的形象显示。","同房間的機器人和隊友均以黃蜂女的形象顯示。"}},
        {"Novidades",new string[]{"Novidades","What's new","Nouveautés","Novità","Neuerungen","Novedades","更新内容","업데이트 소식","Что нового","更新内容","更新內容"}},
        {"Menu no idioma do jogo",new string[]{"Menu no idioma do jogo","Menus follow the game language","Menus dans la langue du jeu","Menu nella lingua del gioco","Menüs in der Spielsprache","Menús en el idioma del juego","ゲームの言語に合わせたメニュー","게임 언어에 맞춘 메뉴","Меню на языке игры","菜单跟随游戏语言","選單跟隨遊戲語言"}},
        {"Convites nos cartões de campanha",new string[]{"Convites nos cartões de campanha","Invite from a campaign slot","Invitation depuis une sauvegarde","Inviti dagli slot campagna","Einladen über Kampagnenplätze","Invitaciones desde las ranuras","セーブ枠から招待","캠페인 슬롯에서 초대","Приглашение из ячейки сохранения","从战役存档邀请","從戰役存檔邀請"}},
        {"Campanha vinculada",new string[]{"Campanha vinculada","Linked campaign","Campagne liée","Campagna collegata","Verknüpfte Kampagne","Campaña vinculada","連携済みキャンペーン","연결된 캠페인","Привязанная кампания","已绑定战役","已綁定戰役"}},
        {"Nova dupla",new string[]{"Nova campanha","New campaign","Nouvelle campagne","Nuova campagna","Neue Kampagne","Nueva campaña","新しいキャンペーン","새 캠페인","Новая кампания","新战役","新戰役"}},
        {"Convidar",new string[]{"Convidar","Invite","Inviter","Invita","Einladen","Invitar","招待","초대","Пригласить","邀请","邀請"}},
        {"Criar sala",new string[]{"Criar sala","Create lobby","Créer un salon","Crea stanza","Lobby erstellen","Crear sala","ロビーを作成","로비 만들기","Создать лобби","创建房间","建立房間"}},
        {"Vínculo indisponível",new string[]{"Vínculo indisponível","Partner unavailable","Partenaire indisponible","Partner non disponibile","Partner nicht verfügbar","Compañero no disponible","パートナー不明","파트너 정보 없음","Напарник недоступен","搭档信息不可用","搭檔資訊無法顯示"}},
        {"Dupla conectada",new string[]{"Grupo conectado","Group online","Groupe connecté","Gruppo connesso","Gruppe verbunden","Grupo conectado","グループ接続中","그룹 연결됨","Группа в сети","小组在线","小組在線"}},
        {"Dupla ausente",new string[]{"Grupo incompleto","Group incomplete","Groupe incomplet","Gruppo incompleto","Gruppe unvollständig","Grupo incompleto","メンバー不足","그룹 인원 부족","Неполная группа","成员未齐","成員未齊"}},
        {"Anterior",new string[]{"Anterior","Previous","Précédente","Precedente","Zurück","Anterior","前へ","이전","Назад","上一页","上一頁"}},
        {"Próxima",new string[]{"Próxima","Next","Suivante","Successiva","Weiter","Siguiente","次へ","다음","Далее","下一页","下一頁"}},
        {"Página",new string[]{"Página","Page","Page","Pagina","Seite","Página","ページ","페이지","Страница","页","頁"}},
        {"Cancelar espera",new string[]{"Cancelar espera","Cancel wait","Annuler l’attente","Annulla attesa","Warten abbrechen","Cancelar espera","待機を中止","대기 취소","Отменить ожидание","取消等待","取消等待"}},
        {"Sair da campanha",new string[]{"Sair da campanha","Leave campaign","Quitter la campagne","Lascia la campagna","Kampagne verlassen","Salir de la campaña","キャンペーンを退出","캠페인 나가기","Выйти из кампании","离开战役","離開戰役"}},
        {"Convide o parceiro da campanha.",new string[]{"Convide o parceiro da campanha.","Invite your campaign partner.","Invitez votre partenaire.","Invita il tuo partner.","Lade deinen Partner ein.","Invita a tu compañero.","パートナーを招待してください。","캠페인 파트너를 초대하세요.","Пригласите напарника.","请邀请战役搭档。","請邀請戰役搭檔。"}},
        {"Após criar a sala, selecione o cartão para convidar seu parceiro.",new string[]{"Após criar a sala, selecione o cartão para convidar seu parceiro.","Select the slot again to invite your partner.","Sélectionnez à nouveau la sauvegarde pour inviter votre partenaire.","Seleziona di nuovo lo slot per invitare il partner.","Wähle den Platz erneut, um deinen Partner einzuladen.","Selecciona otra vez la ranura para invitar a tu compañero.","もう一度セーブ枠を選んで招待してください。","슬롯을 다시 선택해 파트너를 초대하세요.","Снова выберите ячейку, чтобы пригласить напарника.","再次选择存档以邀请搭档。","再次選取存檔以邀請搭檔。"}},
        {"Aguarde a conexão com a Steam.",new string[]{"Aguarde a conexão com a Steam.","Connecting to Steam…","Connexion à Steam…","Connessione a Steam…","Verbindung mit Steam wird hergestellt…","Conectando con Steam…","Steam に接続中…","Steam 연결 중…","Подключение к Steam…","正在连接 Steam…","正在連線至 Steam…"}},
        {"Este perfil pertence a outra dupla.",new string[]{"Este perfil pertence a outra dupla.","This profile belongs to another pair.","Ce profil appartient à un autre duo.","Questo profilo appartiene a un’altra coppia.","Dieses Profil gehört einem anderen Duo.","Este perfil pertenece a otra pareja.","このプロフィールは別のペアのものです。","다른 두 플레이어의 프로필입니다.","Этот профиль принадлежит другой паре.","此档案属于其他搭档。","此檔案屬於其他搭檔。"}},
        {"Use um espaço livre da campanha em dupla.",new string[]{"Use um espaço livre da campanha em dupla.","Choose an empty co-op slot.","Choisissez un emplacement libre en duo.","Scegli uno slot cooperativo libero.","Wähle einen freien Koop-Platz.","Elige una ranura cooperativa vacía.","空の協力セーブ枠を選んでください。","빈 협동 슬롯을 선택하세요.","Выберите пустую ячейку для совместной игры.","请选择空的双人存档位。","請選擇空的雙人存檔欄位。"}},
        {"Este perfil é solo. Escolha um espaço vazio para criar uma campanha.",new string[]{"Este perfil é solo. Escolha um espaço vazio para criar uma campanha.","Solo save. Choose an empty co-op slot.","Sauvegarde solo. Choisissez un emplacement libre en duo.","Salvataggio singolo. Scegli uno slot cooperativo libero.","Einzelspielstand. Wähle einen freien Koop-Platz.","Partida individual. Elige una ranura cooperativa vacía.","ソロ用データです。空の協力セーブ枠を選んでください。","싱글 저장 파일입니다. 빈 협동 슬롯을 선택하세요.","Одиночное сохранение. Выберите пустую ячейку для совместной игры.","这是单人存档。请选择空的双人存档位。","這是單人存檔。請選擇空的雙人存檔欄位。"}},
        {"Use Campanhas em dupla → Nova campanha no menu inicial.",new string[]{"Use Campanhas em dupla → Nova campanha no menu inicial.","Open Co-op campaigns and choose an empty slot.","Ouvrez Campagnes en duo et choisissez un emplacement libre.","Apri Campagne in coppia e scegli uno slot libero.","Öffne Koop-Kampagnen und wähle einen freien Platz.","Abre Campañas en pareja y elige una ranura vacía.","協力キャンペーンから空の枠を選んでください。","협동 캠페인에서 빈 슬롯을 선택하세요.","Откройте совместные кампании и выберите пустую ячейку.","打开双人战役并选择空存档位。","開啟雙人戰役並選擇空存檔欄位。"}},
        {"Selecione o slot {0} da campanha escolhida.",new string[]{"Selecione o slot {0} da campanha escolhida.","Select slot {0} for this campaign.","Sélectionnez l’emplacement {0} de cette campagne.","Seleziona lo slot {0} della campagna.","Wähle Platz {0} für diese Kampagne.","Elige la ranura {0} de esta campaña.","このキャンペーンの枠 {0} を選んでください。","이 캠페인의 슬롯 {0}을 선택하세요.","Выберите ячейку {0} этой кампании.","请选择此战役的存档位 {0}。","請選擇此戰役的存檔欄位 {0}。"}},
        {"O vínculo do slot diverge do save.",new string[]{"O vínculo do slot diverge do save.","Slot and save belong to different campaigns.","L’emplacement et la sauvegarde correspondent à des campagnes différentes.","Slot e salvataggio appartengono a campagne diverse.","Platz und Spielstand gehören zu verschiedenen Kampagnen.","La ranura y la partida pertenecen a campañas distintas.","セーブ枠とデータのキャンペーンが一致しません。","슬롯과 저장 파일의 캠페인이 다릅니다.","Ячейка и сохранение относятся к разным кампаниям.","存档位与存档的战役不一致。","存檔欄位與存檔的戰役不一致。"}},
        {"Entre em uma sala com a dupla original antes de abrir este slot.",new string[]{"Entre em uma sala com a dupla original antes de abrir este slot.","Join a lobby with your original partner to open this slot.","Rejoignez votre partenaire d’origine pour ouvrir cette sauvegarde.","Entra in stanza con il partner originale per aprire lo slot.","Tritt der Lobby deines ursprünglichen Partners bei.","Entra en una sala con tu compañero original para abrir esta ranura.","元のパートナーと同じロビーに入ってください。","처음 함께한 파트너와 로비에 입장하세요.","Войдите в лобби с прежним напарником, чтобы открыть ячейку.","请与原搭档进入同一房间后打开存档。","請與原搭檔進入同一房間後開啟存檔。"}},
        {"Aguardando a escolha do outro jogador…",new string[]{"Aguardando a escolha do outro jogador…","Waiting for your partner’s choice…","En attente du choix du partenaire…","In attesa della scelta del partner…","Warte auf die Auswahl des Partners…","Esperando la elección de tu compañero…","相手の選択を待っています…","파트너의 선택을 기다리는 중…","Ожидание выбора напарника…","等待搭档选择…","等待搭檔選擇…"}},
        {"Aguardando a dupla escolher a mesma campanha e modo…",new string[]{"Aguardando a dupla escolher a mesma campanha e modo…","Waiting for both players to select the same campaign and mode…","En attente du même choix de campagne et de mode…","In attesa che entrambi scelgano la stessa campagna e modalità…","Beide müssen dieselbe Kampagne und denselben Modus wählen…","Esperando a que ambos elijan la misma campaña y modo…","二人が同じキャンペーンとモードを選ぶのを待っています…","두 사람이 같은 캠페인과 모드를 선택하기를 기다리는 중…","Ожидание выбора одинаковой кампании и режима…","等待双方选择相同的战役和模式…","等待雙方選擇相同的戰役與模式…"}},
        {"A dupla não confirmou. Confira a sala e selecione o slot novamente.",new string[]{"A dupla não confirmou. Confira a sala e selecione o slot novamente.","No confirmation. Check the lobby and select the slot again.","Confirmation manquante. Vérifiez le salon et resélectionnez la sauvegarde.","Conferma mancante. Controlla la stanza e riseleziona lo slot.","Bestätigung fehlt. Prüfe die Lobby und wähle den Platz erneut.","Falta confirmación. Comprueba la sala y vuelve a elegir la ranura.","確認できませんでした。ロビーを確認し枠を選び直してください。","확인되지 않았습니다. 로비를 확인하고 슬롯을 다시 선택하세요.","Нет подтверждения. Проверьте лобби и снова выберите ячейку.","未获确认。请检查房间并重新选择存档。","未獲確認。請檢查房間並重新選取存檔。"}},
        {"Dupla confirmada. Boa jornada!",new string[]{"Grupo confirmado. Boa jornada!","Group confirmed. Safe travels!","Groupe confirmé. Bon voyage !","Gruppo confermato. Buon viaggio!","Gruppe bestätigt. Gute Reise!","¡Grupo confirmado! ¡Buen viaje!","全員の準備ができました。よい旅を！","그룹 확인 완료. 즐거운 여행 되세요!","Группа готова. Счастливого пути!","队伍已确认。旅途愉快！","隊伍已確認。旅途愉快！"}},
        {"Reconectando à dupla… A campanha está pausada.",new string[]{"Reconectando ao grupo… Campanha pausada.","Reconnecting to the group… Campaign paused.","Reconnexion au groupe… Campagne en pause.","Riconnessione al gruppo… Campagna in pausa.","Gruppe wird verbunden… Kampagne pausiert.","Reconectando al grupo… Campaña en pausa.","再接続中… キャンペーンを一時停止しました。","그룹 재연결 중… 캠페인이 일시 정지되었습니다.","Восстановление связи с группой… Кампания приостановлена.","正在重新连接小组… 战役已暂停。","正在重新連線至小組… 戰役已暫停。"}},
        {"Dupla reconectada.",new string[]{"Grupo reconectado.","Group reconnected.","Groupe reconnecté.","Gruppo riconnesso.","Gruppe wieder verbunden.","Grupo reconectado.","グループが再接続しました。","그룹이 다시 연결되었습니다.","Связь с группой восстановлена.","小组已重连。","小組已重新連線。"}},
        {"Não foi possível preparar o save da dupla.",new string[]{"Não foi possível preparar o save da dupla.","Could not prepare the co-op save.","Impossible de préparer la sauvegarde en duo.","Impossibile preparare il salvataggio cooperativo.","Koop-Spielstand konnte nicht vorbereitet werden.","No se pudo preparar la partida cooperativa.","協力セーブを準備できませんでした。","협동 저장 파일을 준비할 수 없습니다.","Не удалось подготовить совместное сохранение.","无法准备双人存档。","無法準備雙人存檔。"}},
        {"A sessão da dupla terminou. Voltando ao menu.",new string[]{"A sessão da dupla terminou. Voltando ao menu.","Session ended. Returning to the menu.","Session terminée. Retour au menu.","Sessione terminata. Ritorno al menu.","Sitzung beendet. Zurück zum Menü.","Sesión terminada. Volviendo al menú.","セッションが終了しました。メニューに戻ります。","세션이 종료되었습니다. 메뉴로 돌아갑니다.","Сеанс завершён. Возврат в меню.","会话已结束。正在返回菜单。","連線已結束。正在返回選單。"}},
        {"Confirme o novo jogo com a dupla no menu.",new string[]{"Confirme o novo jogo com a dupla no menu.","Confirm the new game together in the menu.","Confirmez la nouvelle partie à deux dans le menu.","Confermate insieme la nuova partita nel menu.","Bestätigt das neue Spiel gemeinsam im Menü.","Confirmen la nueva partida juntos en el menú.","メニューで二人とも新規ゲームを確定してください。","메뉴에서 두 사람 모두 새 게임을 확인하세요.","Вместе подтвердите новую игру в меню.","请双方在菜单中确认新游戏。","請雙方在選單中確認新遊戲。"}},
        {"Este save requer a dupla original.",new string[]{"Este save requer a dupla original.","This save requires the original pair.","Cette sauvegarde nécessite le duo d’origine.","Serve la coppia originale per questo salvataggio.","Dieser Spielstand erfordert das ursprüngliche Duo.","Esta partida requiere la pareja original.","このセーブには元のペアが必要です。","처음 함께한 두 플레이어가 필요합니다.","Для сохранения нужны оба прежних игрока.","此存档需要原来的两位玩家。","此存檔需要原來的兩位玩家。"}},
        {"Aguardando a dupla chegar à mesma sequência…",new string[]{"Aguardando o grupo chegar à cena…","Waiting for the group to reach the cutscene…","En attente du groupe pour la cinématique…","In attesa del gruppo per la sequenza…","Warte auf die Gruppe am Start der Zwischensequenz…","Esperando al grupo para la escena…","全員がイベントに到着するのを待っています…","그룹이 컷신에 도착하기를 기다리는 중…","Ожидание группы у начала сцены…","等待全员到达过场动画触发点…","等待全員抵達過場動畫觸發點…"}},
        {"Geral",new string[]{"Geral","General","Général","Generale","Allgemein","General","一般","일반","Общие","常规","一般"}},
        {"Ativar PvP",new string[]{"Ativar PvP","Enable PvP","Activer le JcJ","Attiva PvP","PvP aktivieren","Activar JcJ","対人戦を有効化","PvP 활성화","Включить PvP","开启对战","啟用對戰"}},
        {"Mostrar recados",new string[]{"Mostrar recados","Show messages","Afficher les messages","Mostra messaggi","Nachrichten anzeigen","Mostrar mensajes","メッセージを表示","메시지 표시","Показывать сообщения","显示留言","顯示留言"}},
        {"Diagnóstico",new string[]{"Diagnóstico","Diagnostics","Diagnostic","Diagnostica","Diagnose","Diagnóstico","診断","진단","Диагностика","诊断","診斷"}},
        {"Mostrar diagnóstico",new string[]{"Mostrar diagnóstico","Show diagnostics","Afficher le diagnostic","Mostra diagnostica","Diagnose anzeigen","Mostrar diagnóstico","診断を表示","진단 표시","Показывать диагностику","显示诊断","顯示診斷"}},
        {"Rede",new string[]{"Rede","Network","Réseau","Rete","Netzwerk","Red","ネットワーク","네트워크","Сеть","网络","網路"}},
        {"Intervalo de sincronização dos jogadores",new string[]{"Intervalo de sincronização dos jogadores","Player sync interval","Intervalle de synchro des joueurs","Intervallo sincronizzazione giocatori","Spieler-Synchronisationsintervall","Intervalo de sincronización de jugadores","プレイヤー同期間隔","플레이어 동기화 간격","Интервал синхронизации игроков","玩家同步间隔","玩家同步間隔"}},
        {"Intervalo de sincronização dos inimigos",new string[]{"Intervalo de sincronização dos inimigos","Enemy sync interval","Intervalle de synchro des ennemis","Intervallo sincronizzazione nemici","Gegner-Synchronisationsintervall","Intervalo de sincronización de enemigos","敵の同期間隔","적 동기화 간격","Интервал синхронизации врагов","敌人同步间隔","敵人同步間隔"}},
        {"Usar servidor de retransmissão",new string[]{"Usar servidor de retransmissão","Use relay server","Utiliser un serveur relais","Usa server di inoltro","Relayserver verwenden","Usar servidor de retransmisión","中継サーバーを使用","릴레이 서버 사용","Использовать ретранслятор","使用中继服务器","使用中繼伺服器"}},
        {"Endereço do servidor",new string[]{"Endereço do servidor","Server address","Adresse du serveur","Indirizzo del server","Serveradresse","Dirección del servidor","サーバーアドレス","서버 주소","Адрес сервера","服务器地址","伺服器位址"}},
        {"Hospedar em rede local",new string[]{"Hospedar em rede local","Host on LAN","Héberger en réseau local","Ospita in LAN","Im LAN hosten","Alojar en red local","LAN でホスト","LAN 호스팅","Создать игру в LAN","局域网主持","在區域網路主持"}},
        {"Porta da rede local",new string[]{"Porta da rede local","LAN port","Port réseau local","Porta LAN","LAN-Port","Puerto LAN","LAN ポート","LAN 포트","Порт LAN","局域网端口","區域網路連接埠"}},
        {"IP divulgado na rede local",new string[]{"IP divulgado na rede local","Advertised LAN IP","IP locale annoncée","IP LAN comunicato","Bekanntgegebene LAN-IP","IP LAN anunciada","通知する LAN IP","공개 LAN IP","Объявленный IP в LAN","广播的局域网 IP","公布的區域網路 IP"}},
        {"Usar UDP para posições",new string[]{"Usar UDP para posições","Use UDP for positions","Positions via UDP","Posizioni via UDP","Positionen über UDP","Posiciones por UDP","位置情報に UDP を使用","위치 전송에 UDP 사용","Позиции по UDP","通过 UDP 发送位置","透過 UDP 傳送位置"}},
        {"Intervalo de atualização da cena",new string[]{"Intervalo de atualização da cena","Scene update interval","Intervalle de mise à jour de scène","Intervallo aggiornamento scena","Szenen-Aktualisierungsintervall","Intervalo de actualización de escena","シーン更新間隔","장면 갱신 간격","Интервал обновления сцены","场景更新间隔","場景更新間隔"}},
        {"Intervalo de atualização do visual",new string[]{"Intervalo de atualização do visual","Skin update interval","Intervalle de mise à jour d’apparence","Intervallo aggiornamento aspetto","Skin-Aktualisierungsintervall","Intervalo de actualización del aspecto","スキン更新間隔","스킨 갱신 간격","Интервал обновления облика","外观更新间隔","外觀更新間隔"}},
        {"Vida extra dos chefes",new string[]{"Vida extra dos chefes","Extra boss health","Santé supplémentaire des boss","Salute extra dei boss","Zusätzliche Boss-Lebenspunkte","Salud adicional de jefes","ボスの追加体力","보스 추가 체력","Дополнительное здоровье боссов","首领额外生命值","頭目額外生命值"}},
        {"Vida extra dos inimigos",new string[]{"Vida extra dos inimigos","Extra enemy health","Santé supplémentaire des ennemis","Salute extra dei nemici","Zusätzliche Gegner-Lebenspunkte","Salud adicional de enemigos","敵の追加体力","적 추가 체력","Дополнительное здоровье врагов","敌人额外生命值","敵人額外生命值"}},
        {"Aparência",new string[]{"Aparência","Appearance","Apparence","Aspetto","Aussehen","Aspecto","外観","외형","Внешний вид","外观","外觀"}},
        {"Nome do visual",new string[]{"Nome do visual","Skin name","Nom de l’apparence","Nome aspetto","Skinname","Nombre del aspecto","スキン名","스킨 이름","Название облика","外观名称","外觀名稱"}},
        {"Convidar amigos",new string[]{"Convidar amigos","Invite friends","Inviter des amis","Invita amici","Freunde einladen","Invitar amigos","フレンドを招待","친구 초대","Пригласить друзей","邀请好友","邀請好友"}},
        {"Jogadores",new string[]{"Jogadores","Players","Joueurs","Giocatori","Spieler","Jugadores","プレイヤー","플레이어","Игроки","玩家","玩家"}},
        {" na sala: ",new string[]{" na sala: "," in lobby: "," dans le salon : "," in stanza: "," in der Lobby: "," en la sala: ","（ロビー）: "," (로비): "," в лобби: ","（房间）: ","（房間）: "}},
        {"ID da sala: ",new string[]{"ID da sala: ","Lobby ID: ","ID du salon : ","ID stanza: ","Lobby-ID: ","ID de sala: ","ロビー ID: ","로비 ID: ","ID лобби: ","房间 ID: ","房間 ID: "}},
        {"Deixe um recado… (Enter para enviar / Esc para cancelar)",new string[]{"Deixe um recado… (Enter para enviar / Esc para cancelar)","Leave a message… (Enter to send / Esc to cancel)","Message… (Entrée pour envoyer / Échap pour annuler)","Messaggio… (Invio per inviare / Esc per annullare)","Nachricht… (Enter zum Senden / Esc zum Abbrechen)","Mensaje… (Intro para enviar / Esc para cancelar)","メッセージ…（Enter で送信 / Esc で取消）","메시지… (Enter 전송 / Esc 취소)","Сообщение… (Enter — отправить / Esc — отменить)","留言…（Enter 发送 / Esc 取消）","留言…（Enter 傳送 / Esc 取消）"}},
        {"(Nenhum outro jogador na sala)",new string[]{"(Nenhum outro jogador na sala)","(No other players in the lobby)","(Aucun autre joueur dans le salon)","(Nessun altro giocatore nella stanza)","(Keine weiteren Spieler in der Lobby)","(No hay otros jugadores en la sala)","（他のプレイヤーはいません）","(로비에 다른 플레이어가 없습니다)","(В лобби нет других игроков)","（房间内没有其他玩家）","（房間內沒有其他玩家）"}},
        {"Latência e perda de pacotes",new string[]{"Latência e perda de pacotes","Latency and packet loss","Latence et perte de paquets","Latenza e perdita di pacchetti","Latenz und Paketverlust","Latencia y pérdida de paquetes","遅延とパケット損失","지연 및 패킷 손실","Задержка и потеря пакетов","延迟与丢包","延遲與封包遺失"}},
        {"Medindo…",new string[]{"Medindo…","Measuring…","Mesure…","Misurazione…","Messung…","Midiendo…","計測中…","측정 중…","Измерение…","测量中…","測量中…"}},
        {"Sem conexão",new string[]{"Sem conexão","Disconnected","Déconnecté","Disconnesso","Getrennt","Sin conexión","未接続","연결 끊김","Нет соединения","未连接","未連線"}},
        {"Perda",new string[]{"Perda","Loss","Perte","Perdita","Verlust","Pérdida","損失","손실","Потери","丢包","封包遺失"}},
        {"Permite que os jogadores causem dano uns aos outros.",new string[]{"Permite que os jogadores causem dano uns aos outros.","Players can damage each other.","Les joueurs peuvent se blesser mutuellement.","I giocatori possono danneggiarsi a vicenda.","Spieler können einander verletzen.","Los jugadores pueden hacerse daño entre sí.","プレイヤー同士でダメージを与えられます。","플레이어 간 피해를 허용합니다.","Игроки могут ранить друг друга.","玩家可以互相造成伤害。","玩家可互相造成傷害。"}},
        {"Exibe os recados deixados por outros jogadores.",new string[]{"Exibe os recados deixados por outros jogadores.","Display messages left by other players.","Affiche les messages des autres joueurs.","Mostra i messaggi degli altri giocatori.","Zeigt Nachrichten anderer Spieler.","Muestra mensajes de otros jugadores.","他のプレイヤーのメッセージを表示します。","다른 플레이어의 메시지를 표시합니다.","Показывает сообщения других игроков.","显示其他玩家的留言。","顯示其他玩家的留言。"}},
        {"Exibe informações de diagnóstico na tela.",new string[]{"Exibe informações de diagnóstico na tela.","Display multiplayer diagnostics on screen.","Affiche le diagnostic à l’écran.","Mostra la diagnostica a schermo.","Zeigt die Diagnose im Spiel.","Muestra el diagnóstico en pantalla.","診断情報を画面に表示します。","화면에 진단 정보를 표시합니다.","Выводит диагностику на экран.","在屏幕上显示诊断信息。","在畫面上顯示診斷資訊。"}},
        {"Intervalo entre os envios da posição dos jogadores. Recomendação: de 10 a 20 envios por segundo.",new string[]{"Intervalo entre os envios da posição dos jogadores. Recomendação: de 10 a 20 envios por segundo.","Time between player updates. Recommended: 10–20 updates/s.","Délai entre envois. Conseil : 10 à 20 envois/s.","Tempo fra invii. Consigliati 10–20 invii/s.","Zeit zwischen Updates. Empfohlen: 10–20 pro Sekunde.","Tiempo entre envíos. Se recomiendan 10–20 por segundo.","プレイヤー更新の間隔。毎秒10～20回を推奨。","플레이어 갱신 간격. 초당 10~20회 권장.","Интервал отправки позиций. Рекомендуется 10–20 раз/с.","玩家位置发送间隔。建议每秒 10–20 次。","玩家位置傳送間隔。建議每秒 10–20 次。"}},
        {"Intervalo entre os envios da posição dos inimigos. Recomendação: 10 envios por segundo.",new string[]{"Intervalo entre os envios da posição dos inimigos. Recomendação: 10 envios por segundo.","Time between enemy updates. Recommended: 10 updates/s.","Délai entre envois ennemis. Conseil : 10 envois/s.","Intervallo nemici. Consigliati 10 invii/s.","Zeit zwischen Gegnerupdates. Empfohlen: 10 pro Sekunde.","Intervalo para enemigos. Se recomiendan 10 envíos/s.","敵の更新間隔。毎秒10回を推奨。","적 갱신 간격. 초당 10회 권장.","Интервал обновления врагов. Рекомендуется 10 раз/с.","敌人更新间隔。建议每秒 10 次。","敵人更新間隔。建議每秒 10 次。"}},
        {"Usa um servidor de retransmissão no lugar da conexão direta pela Steam. Indicado para salas grandes (por exemplo, 30 jogadores). Vale para as salas que você cria. Ao entrar em outra sala, você usa a configuração do anfitrião.",new string[]{"Usa um servidor de retransmissão no lugar da conexão direta pela Steam. Indicado para salas grandes (por exemplo, 30 jogadores). Vale para as salas que você cria. Ao entrar em outra sala, você usa a configuração do anfitrião.","Use a relay for large lobbies. The host chooses the transport.","Utilise un relais pour les grands salons. L’hôte choisit le transport.","Usa un relay per stanze grandi. Decide l’host.","Relay für große Lobbys. Der Host bestimmt die Verbindung.","Usa un servidor de retransmisión para salas grandes. Lo elige el anfitrión.","大人数のロビー向けの中継接続。ホストが選択します。","대형 로비용 릴레이입니다. 호스트가 선택합니다.","Ретранслятор для больших лобби. Подключение выбирает хост.","大型房间可使用中继。连接方式由房主选择。","大型房間可使用中繼。連線方式由房主選擇。"}},
        {"Endereço no formato IP:porta. Usado quando a retransmissão está ativada.",new string[]{"Endereço no formato IP:porta. Usado quando a retransmissão está ativada.","Relay address in IP:port format.","Adresse du relais au format IP:port.","Indirizzo relay nel formato IP:porta.","Relay-Adresse im Format IP:Port.","Dirección del servidor en formato IP:puerto.","中継先を IP:ポートで指定します。","IP:포트 형식의 릴레이 주소입니다.","Адрес ретранслятора в формате IP:порт.","中继地址，格式为 IP:端口。","中繼位址，格式為 IP:連接埠。"}},
        {"Hospeda a sala no seu PC usando a rede local ou uma VPN como o Radmin. Tem prioridade sobre o servidor de retransmissão. Só o anfitrião precisa ativar: os convidados entram pelo convite da Steam. Se o Windows solicitar, permita o acesso do jogo no firewall.",new string[]{"Hospeda a sala no seu PC usando a rede local ou uma VPN como o Radmin. Tem prioridade sobre o servidor de retransmissão. Só o anfitrião precisa ativar: os convidados entram pelo convite da Steam. Se o Windows solicitar, permita o acesso do jogo no firewall.","Host on LAN or VPN. Guests join by Steam invitation.","Hébergement via LAN ou VPN. Les invités rejoignent via Steam.","Ospita via LAN o VPN. Gli ospiti entrano su invito Steam.","Per LAN oder VPN hosten. Gäste treten über Steam bei.","Aloja por LAN o VPN. Los invitados entran mediante Steam.","LAN または VPN でホストし、Steam で招待します。","LAN 또는 VPN에서 호스팅하고 Steam으로 초대합니다.","Игра по LAN или VPN. Вход по приглашению Steam.","通过局域网或 VPN 主持，客人通过 Steam 邀请加入。","透過區域網路或 VPN 主持，來賓透過 Steam 邀請加入。"}},
        {"Porta usada pelo servidor local para TCP e UDP.",new string[]{"Porta usada pelo servidor local para TCP e UDP.","TCP and UDP port for the local server.","Port TCP et UDP du serveur local.","Porta TCP e UDP del server locale.","TCP- und UDP-Port des lokalen Servers.","Puerto TCP y UDP del servidor local.","ローカルサーバーの TCP/UDP ポート。","로컬 서버의 TCP 및 UDP 포트입니다.","Порт TCP и UDP локального сервера.","本地服务器的 TCP/UDP 端口。","本機伺服器的 TCP/UDP 連接埠。"}},
        {"IP que os convidados usam para se conectar. Deixe em branco para detectar automaticamente. O mod procura primeiro um IP 26.x.x.x do Radmin VPN e depois um endereço da rede local.",new string[]{"IP que os convidados usam para se conectar. Deixe em branco para detectar automaticamente. O mod procura primeiro um IP 26.x.x.x do Radmin VPN e depois um endereço da rede local.","Leave empty for automatic detection. Radmin VPN takes priority.","Laissez vide pour la détection automatique. Priorité à Radmin VPN.","Lascia vuoto per il rilevamento automatico. Priorità a Radmin VPN.","Leer lassen für automatische Erkennung. Radmin VPN hat Vorrang.","Déjalo vacío para detección automática. Radmin VPN tiene prioridad.","空欄で自動検出。Radmin VPN が優先されます。","비워 두면 자동 감지합니다. Radmin VPN이 우선됩니다.","Оставьте пустым для автоопределения. Приоритет у Radmin VPN.","留空自动检测，优先使用 Radmin VPN。","留空自動偵測，優先使用 Radmin VPN。"}},
        {"Envia posições por UDP. Se houver muita perda de pacotes, desative para usar TCP. A entrega será garantida, mas pode haver pequenos atrasos ou travamentos.",new string[]{"Envia posições por UDP. Se houver muita perda de pacotes, desative para usar TCP. A entrega será garantida, mas pode haver pequenos atrasos ou travamentos.","Send positions over UDP. Disable to use TCP if packets are lost.","Positions par UDP. Désactivez pour utiliser TCP en cas de pertes.","Invia posizioni via UDP. Disattiva per usare TCP in caso di perdite.","Positionen über UDP senden. Bei Verlusten deaktivieren für TCP.","Envía posiciones por UDP. Desactívalo para usar TCP si hay pérdidas.","位置を UDP で送信。損失が多い場合は無効にして TCP を使用。","UDP로 위치를 전송합니다. 손실이 많으면 꺼서 TCP를 사용하세요.","Передача позиций по UDP. При потерях отключите для перехода на TCP.","使用 UDP 发送位置。丢包时可关闭以使用 TCP。","使用 UDP 傳送位置。遺失封包時可關閉以使用 TCP。"}},
        {"Tempo em segundos entre confirmações de quem controla a cena. Os pacotes são pequenos, inclusive em salas cheias.",new string[]{"Tempo em segundos entre confirmações de quem controla a cena. Os pacotes são pequenos, inclusive em salas cheias.","Seconds between scene authority updates.","Secondes entre confirmations du contrôle de scène.","Secondi fra le conferme del controllo scena.","Sekunden zwischen Aktualisierungen der Szenenzuständigkeit.","Segundos entre confirmaciones del control de escena.","シーン制御の確認間隔（秒）。","장면 제어권 갱신 간격(초).","Интервал проверки управления сценой в секундах.","场景控制权确认间隔（秒）。","場景控制權確認間隔（秒）。"}},
        {"Tempo em segundos entre os reenvios do nome do visual. Como ele muda pouco, pode ser reenviado com menos frequência que a cena.",new string[]{"Tempo em segundos entre os reenvios do nome do visual. Como ele muda pouco, pode ser reenviado com menos frequência que a cena.","Seconds between skin name updates.","Secondes entre envois du nom d’apparence.","Secondi fra gli invii del nome aspetto.","Sekunden zwischen Skin-Aktualisierungen.","Segundos entre envíos del nombre del aspecto.","スキン名の送信間隔（秒）。","스킨 이름 전송 간격(초).","Интервал обновления названия облика в секундах.","外观名称更新间隔（秒）。","外觀名稱更新間隔（秒）。"}},
        {"Multiplicador de vida por jogador adicional. Use 0 para manter a vida original ou 1 para acrescentar 100% da vida base a cada jogador extra.",new string[]{"Multiplicador de vida por jogador adicional. Use 0 para manter a vida original ou 1 para acrescentar 100% da vida base a cada jogador extra.","Extra boss health per additional player. 0 = none; 1 = full base health.","Santé de boss par joueur en plus. 0 = aucune ; 1 = santé de base.","Salute extra dei boss per giocatore aggiuntivo. 0 = nulla, 1 = salute base.","Zusätzliche Boss-LP pro weiterem Spieler. 0 = keine, 1 = volle Basis-LP.","Salud extra del jefe por jugador adicional. 0 = ninguna, 1 = salud base.","追加プレイヤーごとのボス体力。0 は追加なし、1 は基本体力分。","추가 플레이어당 보스 체력. 0은 추가 없음, 1은 기본 체력만큼 추가.","Здоровье босса за дополнительного игрока. 0 — без прибавки, 1 — базовое здоровье.","每位额外玩家增加的首领生命。0 不增加，1 增加一倍基础生命。","每位額外玩家增加的頭目生命。0 不增加，1 增加一倍基礎生命。"}},
        {"Multiplicador de vida dos inimigos comuns por jogador adicional. Use 0 para manter a vida original ou 1 para acrescentar 100% da vida base a cada jogador extra.",new string[]{"Multiplicador de vida dos inimigos comuns por jogador adicional. Use 0 para manter a vida original ou 1 para acrescentar 100% da vida base a cada jogador extra.","Extra enemy health per additional player. 0 = none; 1 = full base health.","Santé des ennemis par joueur en plus. 0 = aucune ; 1 = santé de base.","Salute extra dei nemici per giocatore aggiuntivo. 0 = nulla, 1 = salute base.","Zusätzliche Gegner-LP pro weiterem Spieler. 0 = keine, 1 = volle Basis-LP.","Salud extra del enemigo por jugador adicional. 0 = ninguna, 1 = salud base.","追加プレイヤーごとの敵体力。0 は追加なし、1 は基本体力分。","추가 플레이어당 적 체력. 0은 추가 없음, 1은 기본 체력만큼 추가.","Здоровье врага за дополнительного игрока. 0 — без прибавки, 1 — базовое здоровье.","每位额外玩家增加的敌人生命。0 不增加，1 增加一倍基础生命。","每位額外玩家增加的敵人生命。0 不增加，1 增加一倍基礎生命。"}},
        {"Nome da pasta do visual em BepInEx/plugins/XvX/skin/. Use um nome único e inclua a versão, por exemplo, abcd123.",new string[]{"Nome da pasta do visual em BepInEx/plugins/XvX/skin/. Use um nome único e inclua a versão, por exemplo, abcd123.","Skin folder inside BepInEx/plugins/XvX/skin/. Include a version in its name.","Dossier dans BepInEx/plugins/XvX/skin/. Ajoutez une version au nom.","Cartella in BepInEx/plugins/XvX/skin/. Includi la versione nel nome.","Ordner unter BepInEx/plugins/XvX/skin/. Version im Namen angeben.","Carpeta en BepInEx/plugins/XvX/skin/. Incluye la versión en el nombre.","BepInEx/plugins/XvX/skin/ 内のフォルダー名。バージョンを含めます。","BepInEx/plugins/XvX/skin/ 안의 폴더 이름에 버전을 넣으세요.","Папка в BepInEx/plugins/XvX/skin/. Укажите версию в названии.","BepInEx/plugins/XvX/skin/ 内的文件夹，请在名称中加入版本。","BepInEx/plugins/XvX/skin/ 內的資料夾，請在名稱中加入版本。"}},
        {"Este save é solo. Para jogar em dupla, comecem em slots vazios.",new string[]{"Este save é solo. Para jogar em dupla, comecem em slots vazios.","Solo save. Choose an empty co-op slot.","Sauvegarde solo. Choisissez un emplacement libre en duo.","Salvataggio singolo. Scegli uno slot cooperativo libero.","Einzelspielstand. Wähle einen freien Koop-Platz.","Partida individual. Elige una ranura cooperativa vacía.","ソロ用データです。空の協力セーブ枠を選んでください。","싱글 저장 파일입니다. 빈 협동 슬롯을 선택하세요.","Одиночное сохранение. Выберите пустую ячейку для совместной игры.","这是单人存档。请选择空的双人存档位。","這是單人存檔。請選擇空的雙人存檔欄位。"}},
        {"Esse slot já pertence a uma campanha. Use um slot vazio.",new string[]{"Esse slot já pertence a uma campanha. Use um slot vazio.","Choose an empty co-op slot.","Choisissez un emplacement libre en duo.","Scegli uno slot cooperativo libero.","Wähle einen freien Koop-Platz.","Elige una ranura cooperativa vacía.","空の協力セーブ枠を選んでください。","빈 협동 슬롯을 선택하세요.","Выберите пустую ячейку для совместной игры.","请选择空的双人存档位。","請選擇空的雙人存檔欄位。"}},
        {"Este save pertence a outra dupla.",new string[]{"Este save pertence a outra dupla.","This profile belongs to another pair.","Ce profil appartient à un autre duo.","Questo profilo appartiene a un’altra coppia.","Dieses Profil gehört einem anderen Duo.","Este perfil pertenece a otra pareja.","このプロフィールは別のペアのものです。","다른 두 플레이어의 프로필입니다.","Этот профиль принадлежит другой паре.","此档案属于其他搭档。","此檔案屬於其他搭檔。"}},
        {"<b>Latência e perda de pacotes</b> (F7 para fechar)\n",new string[]{"<b>Latência e perda de pacotes</b> (F7 para fechar)\n","<b>Latency and packet loss</b> · F7\n","<b>Latence et perte de paquets</b> · F7\n","<b>Latenza e perdita di pacchetti</b> · F7\n","<b>Latenz und Paketverlust</b> · F7\n","<b>Latencia y pérdida de paquetes</b> · F7\n","<b>遅延とパケット損失</b> · F7\n","<b>지연 및 패킷 손실</b> · F7\n","<b>Задержка и потеря пакетов</b> · F7\n","<b>延迟与丢包</b> · F7\n","<b>延遲與封包遺失</b> · F7\n"}},
        {": <color=#999999>Medindo…</color>\n",new string[]{": <color=#999999>Medindo…</color>\n",": <color=#999999>Measuring…</color>\n",": <color=#999999>Mesure…</color>\n",": <color=#999999>Misurazione…</color>\n",": <color=#999999>Messung…</color>\n",": <color=#999999>Midiendo…</color>\n",": <color=#999999>計測中…</color>\n",": <color=#999999>측정 중…</color>\n",": <color=#999999>Измерение…</color>\n",": <color=#999999>测量中…</color>\n",": <color=#999999>測量中…</color>\n"}},
        {"<color=#FF5555>Sem conexão",new string[]{"<color=#FF5555>Sem conexão","<color=#FF5555>Disconnected","<color=#FF5555>Déconnecté","<color=#FF5555>Disconnesso","<color=#FF5555>Getrennt","<color=#FF5555>Sin conexión","<color=#FF5555>未接続","<color=#FF5555>연결 끊김","<color=#FF5555>Нет соединения","<color=#FF5555>未连接","<color=#FF5555>未連線"}},
        {"<color={0}>{1:F0} ms  Perda: {2:F0}%</color>",new string[]{"<color={0}>{1:F0} ms  Perda: {2:F0}%</color>","<color={0}>{1:F0} ms  Loss: {2:F0}%</color>","<color={0}>{1:F0} ms  Perte: {2:F0}%</color>","<color={0}>{1:F0} ms  Perdita: {2:F0}%</color>","<color={0}>{1:F0} ms  Verlust: {2:F0}%</color>","<color={0}>{1:F0} ms  Pérdida: {2:F0}%</color>","<color={0}>{1:F0} ms  損失: {2:F0}%</color>","<color={0}>{1:F0} ms  손실: {2:F0}%</color>","<color={0}>{1:F0} ms  Потери: {2:F0}%</color>","<color={0}>{1:F0} ms  丢包: {2:F0}%</color>","<color={0}>{1:F0} ms  封包遺失: {2:F0}%</color>"}},
        {"Conexão: Steam P2P\n",new string[]{"Conexão: Steam P2P\n","Steam P2P\n","Steam P2P\n","Steam P2P\n","Steam P2P\n","Steam P2P\n","Steam P2P\n","Steam P2P\n","Steam P2P\n","Steam P2P\n","Steam P2P\n"}},
        {"Conexão: rede local → ",new string[]{"Conexão: rede local → ","LAN → ","LAN → ","LAN → ","LAN → ","LAN → ","LAN → ","LAN → ","LAN → ","LAN → ","LAN → "}},
        {"Conexão: rede local (você hospeda, porta ",new string[]{"Conexão: rede local (você hospeda, porta ","LAN (host: ","LAN (hôte : ","LAN (host: ","LAN (Host: ","LAN (anfitrión: ","LAN（ホスト: ","LAN (호스트: ","LAN (хост: ","LAN（主机: ","LAN（主機: "}},
        {"Conexão: servidor de retransmissão ",new string[]{"Conexão: servidor de retransmissão ","Relay: ","Relais : ","Relay: ","Relay: ","Retransmisión: ","中継: ","릴레이: ","Ретранслятор: ","中继: ","中繼: "}},
        {"Configurações dos mods",new string[]{"Configurações dos mods","Mod settings","Réglages des mods","Impostazioni mod","Mod-Einstellungen","Ajustes de mods","Mod 設定","모드 설정","Настройки модов","模组设置","模組設定"}},
        {"Mods sem opções: ",new string[]{"Mods sem opções: ","Mods without settings: ","Mods sans options : ","Mod senza opzioni: ","Mods ohne Optionen: ","Mods sin opciones: ","設定のない Mod: ","설정 없는 모드: ","Моды без настроек: ","无选项模组: ","無選項模組: "}},
        {"Opções gerais",new string[]{"Opções gerais","General settings","Options générales","Opzioni generali","Allgemeine Optionen","Opciones generales","一般設定","일반 설정","Общие настройки","常规设置","一般設定"}},
        {"Atalhos de teclado",new string[]{"Atalhos de teclado","Keyboard shortcuts","Raccourcis clavier","Scorciatoie da tastiera","Tastenkürzel","Atajos de teclado","キー設定","단축키","Сочетания клавиш","快捷键","快速鍵"}},
        {"Opções avançadas",new string[]{"Opções avançadas","Advanced settings","Options avancées","Opzioni avanzate","Erweiterte Optionen","Opciones avanzadas","詳細設定","고급 설정","Расширенные настройки","高级设置","進階設定"}},
        {"Abrir log",new string[]{"Abrir log","Open log","Ouvrir le journal","Apri registro","Protokoll öffnen","Abrir registro","ログを開く","로그 열기","Открыть журнал","打开日志","開啟日誌"}},
        {"Fechar",new string[]{"Fechar","Close","Fermer","Chiudi","Schließen","Cerrar","閉じる","닫기","Закрыть","关闭","關閉"}},
        {"Buscar: ",new string[]{"Buscar: ","Search: ","Rechercher : ","Cerca: ","Suche: ","Buscar: ","検索: ","검색: ","Поиск: ","搜索: ","搜尋: "}},
        {"Limpar",new string[]{"Limpar","Clear","Effacer","Cancella","Leeren","Limpiar","消去","지우기","Очистить","清除","清除"}},
        {"Recolher tudo",new string[]{"Recolher tudo","Collapse all","Tout réduire","Comprimi tutto","Alle einklappen","Contraer todo","すべて折りたたむ","모두 접기","Свернуть всё","全部折叠","全部摺疊"}},
        {"Expandir tudo",new string[]{"Expandir tudo","Expand all","Tout développer","Espandi tutto","Alle ausklappen","Expandir todo","すべて展開","모두 펼치기","Развернуть всё","全部展开","全部展開"}},
        {"Pressione uma tecla",new string[]{"Pressione uma tecla","Press a key","Appuyez sur une touche","Premi un tasto","Taste drücken","Pulsa una tecla","キーを押してください","키를 누르세요","Нажмите клавишу","请按键","請按鍵"}},
        {"Cancelar",new string[]{"Cancelar","Cancel","Annuler","Annulla","Abbrechen","Cancelar","キャンセル","취소","Отмена","取消","取消"}},
        {"Definir…",new string[]{"Definir…","Set…","Définir…","Imposta…","Festlegen…","Asignar…","設定…","설정…","Назначить…","设置…","設定…"}},
        {"Pressione a combinação de teclas",new string[]{"Pressione a combinação de teclas","Press the shortcut","Appuyez sur le raccourci","Premi la combinazione","Tastenkombination drücken","Pulsa la combinación","キーの組み合わせを入力","키 조합을 누르세요","Нажмите сочетание клавиш","请按组合键","請按組合鍵"}},
        {"Pressione a tecla que deseja usar.",new string[]{"Pressione a tecla que deseja usar.","Press the key to assign.","Appuyez sur la touche à utiliser.","Premi il tasto da assegnare.","Gewünschte Taste drücken.","Pulsa la tecla que quieras usar.","割り当てるキーを押してください。","지정할 키를 누르세요.","Нажмите нужную клавишу.","请按要分配的键。","請按要指派的按鍵。"}},
        {"Arraste a janela para movê-la. Ela continua aberta enquanto você joga.",new string[]{"Arraste a janela para movê-la. Ela continua aberta enquanto você joga.","Drag to move the window. It can stay open during play.","Déplacez la fenêtre en la faisant glisser, même en jeu.","Trascina la finestra per spostarla anche durante la partita.","Ziehe das Fenster, um es auch im Spiel zu verschieben.","Arrastra la ventana para moverla durante la partida.","ドラッグで移動。プレイ中も開いたままにできます。","드래그해서 이동하세요. 플레이 중에도 열어 둘 수 있습니다.","Перетащите окно. Его можно оставить открытым во время игры.","拖动窗口可移动位置。游戏中可保持打开。","拖曳視窗可移動位置。遊戲中可保持開啟。"}},
        {"Clique no nome de um mod para expandi-lo. Clique em uma opção ou grupo para ler a descrição.",new string[]{"Clique no nome de um mod para expandi-lo. Clique em uma opção ou grupo para ler a descrição.","Select a mod to expand it. Select a setting to read its description.","Sélectionnez un mod pour le développer et une option pour lire sa description.","Seleziona una mod per espanderla e un’opzione per la descrizione.","Mod zum Ausklappen wählen. Eine Option zeigt ihre Beschreibung.","Selecciona un mod para expandirlo y una opción para ver su descripción.","Mod を選んで展開し、設定を選んで説明を表示します。","모드를 선택해 펼치고 설정을 선택해 설명을 보세요.","Выберите мод, чтобы раскрыть его, и параметр для просмотра описания.","选择模组以展开，选择选项查看说明。","選取模組以展開，選取選項查看說明。"}},
        {"Falha ao exibir esta opção. Consulte o log.",new string[]{"Falha ao exibir esta opção. Consulte o log.","Could not display this setting. See the log.","Impossible d’afficher cette option. Consultez le journal.","Impossibile mostrare l’opzione. Consulta il registro.","Anzeige fehlgeschlagen. Siehe Protokoll.","No se pudo mostrar la opción. Consulta el registro.","設定を表示できません。ログを確認してください。","설정을 표시할 수 없습니다. 로그를 확인하세요.","Не удалось отобразить настройку. См. журнал.","无法显示此选项，请查看日志。","無法顯示此選項，請查看日誌。"}},
        {"Recado: ",new string[]{"Recado: ","Message: ","Message : ","Messaggio: ","Nachricht: ","Mensaje: ","メッセージ: ","메시지: ","Сообщение: ","留言: ","留言: "}},
        {"Cena atual dos jogadores",new string[]{"Cena atual dos jogadores","Player locations","Scènes des joueurs","Scene dei giocatori","Spielerszenen","Escenas de los jugadores","プレイヤーのシーン","플레이어 장면","Сцены игроков","玩家场景","玩家場景"}},
        {"Controle das cenas",new string[]{"Controle das cenas","Scene authority","Contrôle des scènes","Controllo scene","Szenensteuerung","Control de escenas","シーン制御","장면 제어권","Управление сценами","场景控制权","場景控制權"}},
        {"Inimigos derrotados",new string[]{"Inimigos derrotados","Defeated enemies","Ennemis vaincus","Nemici sconfitti","Besiegte Gegner","Enemigos derrotados","倒した敵","처치한 적","Побеждённые враги","已击败敌人","已擊敗敵人"}},
        {"Dados das ondas de combate",new string[]{"Dados das ondas de combate","Combat wave data","Données des vagues","Dati ondate","Daten der Gegnerwellen","Datos de oleadas","戦闘ウェーブ情報","전투 웨이브 정보","Данные волн боя","战斗波次信息","戰鬥波次資訊"}},
        {"Sala criada! ID: ",new string[]{"Sala criada! ID: ","Lobby created! ID: ","Salon créé ! ID : ","Stanza creata! ID: ","Lobby erstellt! ID: ","¡Sala creada! ID: ","ロビー作成！ ID: ","로비 생성! ID: ","Лобби создано! ID: ","房间已创建！ID: ","房間已建立！ID: "}},
        {"Convite de ",new string[]{"Convite de ","Invitation from ","Invitation de ","Invito da ","Einladung von ","Invitación de ","招待: ","초대: ","Приглашение от ","邀请来自 ","邀請來自 "}},
        {" recebido",new string[]{" recebido"," received"," reçue"," ricevuto"," erhalten"," recibida"," を受信"," 수신"," получено","（已收到）","（已收到）"}},
        {"Membro da sala: ",new string[]{"Membro da sala: ","Lobby member: ","Membre du salon : ","Membro stanza: ","Lobby-Mitglied: ","Miembro de la sala: ","ロビーメンバー: ","로비 멤버: ","Участник лобби: ","房间成员: ","房間成員: "}},
        {"Recado enviado!",new string[]{"Recado enviado!","Message sent!","Message envoyé !","Messaggio inviato!","Nachricht gesendet!","¡Mensaje enviado!","送信しました！","메시지를 보냈습니다!","Сообщение отправлено!","留言已发送！","留言已傳送！"}},
        {"Recados carregados: {0}",new string[]{"Recados carregados: {0}","Messages loaded: {0}","Messages chargés : {0}","Messaggi caricati: {0}","Nachrichten geladen: {0}","Mensajes cargados: {0}","読み込んだメッセージ: {0}","불러온 메시지: {0}","Загружено сообщений: {0}","已加载留言: {0}","已載入留言: {0}"}},
        {"Falha ao enviar o recado: {0}\n{1}",new string[]{"Falha ao enviar o recado: {0}\n{1}","Message could not be sent: {0}\n{1}","Échec de l’envoi : {0}\n{1}","Invio non riuscito: {0}\n{1}","Senden fehlgeschlagen: {0}\n{1}","Error al enviar: {0}\n{1}","送信失敗: {0}\n{1}","전송 실패: {0}\n{1}","Ошибка отправки: {0}\n{1}","发送失败: {0}\n{1}","傳送失敗: {0}\n{1}"}},
        {"Falha ao carregar os recados: {0}\n{1}",new string[]{"Falha ao carregar os recados: {0}\n{1}","Could not load messages: {0}\n{1}","Échec du chargement : {0}\n{1}","Caricamento non riuscito: {0}\n{1}","Laden fehlgeschlagen: {0}\n{1}","Error al cargar: {0}\n{1}","読み込み失敗: {0}\n{1}","불러오기 실패: {0}\n{1}","Ошибка загрузки: {0}\n{1}","加载失败: {0}\n{1}","載入失敗: {0}\n{1}"}},
        {"<color=#FFCC55>Confira se o Radmin está na rede do anfitrião\ne se o firewall dele permite a porta TCP/UDP do jogo.</color>\n",new string[]{"<color=#FFCC55>Confira se o Radmin está na rede do anfitrião\ne se o firewall dele permite a porta TCP/UDP do jogo.</color>\n","<color=#FFCC55>Check the host’s Radmin network and TCP/UDP firewall rules.</color>\n","<color=#FFCC55>Vérifiez le réseau Radmin de l’hôte et son pare-feu TCP/UDP.</color>\n","<color=#FFCC55>Verifica la rete Radmin e il firewall TCP/UDP dell’host.</color>\n","<color=#FFCC55>Radmin-Netzwerk und TCP/UDP-Firewall des Hosts prüfen.</color>\n","<color=#FFCC55>Comprueba la red Radmin y el cortafuegos TCP/UDP del anfitrión.</color>\n","<color=#FFCC55>ホストの Radmin ネットワークと TCP/UDP ファイアウォールを確認してください。</color>\n","<color=#FFCC55>호스트의 Radmin 네트워크와 TCP/UDP 방화벽을 확인하세요.</color>\n","<color=#FFCC55>Проверьте сеть Radmin хоста и правила TCP/UDP его брандмауэра.</color>\n","<color=#FFCC55>请检查房主的 Radmin 网络及 TCP/UDP 防火墙。</color>\n","<color=#FFCC55>請確認房主的 Radmin 網路及 TCP/UDP 防火牆。</color>\n"}},
        {"Inicialização pela biblioteca Steam",new string[]{"Inicialização pela biblioteca Steam","Launch from your Steam library","Lancement depuis la bibliothèque Steam","Avvio dalla libreria Steam","Start aus der Steam-Bibliothek","Inicio desde la biblioteca de Steam","Steam ライブラリから起動","Steam 라이브러리에서 실행","Запуск из библиотеки Steam","从 Steam 库启动","從 Steam 收藏庫啟動"}},
        {"Reconexão e nomes dos parceiros",new string[]{"Reconexão e nomes dos parceiros","Reconnection and partner names","Reconnexion et noms des partenaires","Riconnessione e nomi dei compagni","Wiederverbindung und Partnernamen","Reconexión y nombres de compañeros","再接続とパートナー名","재연결 및 파트너 이름","Переподключение и имена напарников","重连与搭档名称","重新連線與搭檔名稱"}},
        {"Convite de campanha",new string[]{"Convite de campanha","Campaign invitation","Invitation de campagne","Invito alla campagna","Kampagneneinladung","Invitación de campaña","キャンペーンへの招待","캠페인 초대","Приглашение в кампанию","战役邀请","戰役邀請"}},
        {"Confirmar",new string[]{"Confirmar","Confirm","Confirmer","Conferma","Bestätigen","Confirmar","確認","확인","Подтвердить","确认","確認"}},
        {"Aguardando confirmação",new string[]{"Aguardando confirmação","Waiting for confirmation","En attente de confirmation","In attesa di conferma","Warte auf Bestätigung","Esperando confirmación","確認待ち","확인 대기 중","Ожидание подтверждения","等待确认","等待確認"}},
        {"Carregando a dupla",new string[]{"Aguardando o grupo carregar","Waiting for the group to load","Chargement du groupe","Caricamento del gruppo","Warten auf die Gruppe","Esperando la carga del grupo","全員の読み込みを待っています","그룹 로딩 대기 중","Ожидание загрузки группы","等待全员加载","等待全員載入"}},
        {"Morte permanente",new string[]{"Morte permanente","Permadeath","Mort permanente","Morte permanente","Permanenter Tod","Muerte permanente","永久死亡","영구 사망","Перманентная смерть","永久死亡","永久死亡"}},
        {"Desafio de chefes",new string[]{"Desafio de chefes","Boss rush","Défi des boss","Sfida dei boss","Boss-Ansturm","Desafío de jefes","ボスラッシュ","보스 러시","Испытание боссами","首领挑战","頭目挑戰"}},
        {"Espaço de campanha indisponível",new string[]{"Espaço de campanha indisponível","Campaign slot unavailable","Emplacement indisponible","Slot campagna non disponibile","Kampagnenplatz nicht verfügbar","Ranura no disponible","セーブ枠が利用できません","캠페인 슬롯 사용 불가","Ячейка кампании недоступна","战役存档位不可用","戰役存檔欄位無法使用"}},
        {"O anfitrião escolhe a campanha",new string[]{"O anfitrião escolhe a campanha","The host chooses the campaign","L’hôte choisit la campagne","L’host sceglie la campagna","Der Host wählt die Kampagne","El anfitrión elige la campaña","ホストがキャンペーンを選択します","호스트가 캠페인을 선택합니다","Кампанию выбирает хозяин лобби","房主选择战役","房主選擇戰役"}},
        {"Reconexão durante a partida",new string[]{"Reconexão durante a partida","Reconnecting during play","Reconnexion en jeu","Riconnessione in partita","Wiederverbindung im Spiel","Reconexión durante la partida","プレイ中の再接続","플레이 중 재연결","Переподключение в игре","游戏中重新连接","遊戲中重新連線"}},
        {"Campanhas para 2 a 4 jogadores",new string[]{"Campanhas para 2 a 4 jogadores","Campaigns for 2–4 players","Campagnes pour 2 à 4 joueurs","Campagne per 2–4 giocatori","Kampagnen für 2–4 Spieler","Campañas para 2–4 jugadores","2～4人用キャンペーン","2~4인 캠페인","Кампании для 2–4 игроков","2至4人战役","2至4人戰役"}},
        {"Seguir sem o grupo",new string[]{"Seguir sem o grupo","Continue without the group","Continuer sans le groupe","Continua senza il gruppo","Ohne Gruppe fortfahren","Seguir sin el grupo","仲間を待たずに進む","동료 없이 계속","Продолжить без группы","不等队友继续","不等隊友繼續"}},
        {"Sequência liberada sem o grupo.",new string[]{"Sequência liberada sem o grupo.","Sequence released without the group.","Séquence lancée sans le groupe.","Sequenza avviata senza il gruppo.","Sequenz ohne Gruppe freigegeben.","Secuencia liberada sin el grupo.","仲間を待たずにシーンを再生しました。","동료 없이 장면을 진행했습니다.","Сцена запущена без группы.","已在没有队友的情况下继续过场。","已在沒有隊友的情況下繼續過場。"}},
        {"{0} marcou um ponto",new string[]{"{0} marcou um ponto","{0} placed a marker","{0} a placé un repère","{0} ha segnato un punto","{0} hat eine Markierung gesetzt","{0} marcó un punto","{0}がマーカーを置きました","{0}님이 위치를 표시했습니다","{0} ставит метку","{0} 标记了一个位置","{0} 標記了一個位置"}},
        {"{0} marcou um ponto em {1}",new string[]{"{0} marcou um ponto em {1}","{0} placed a marker in {1}","{0} a placé un repère : {1}","{0} ha segnato un punto in {1}","{0} hat in {1} eine Markierung gesetzt","{0} marcó un punto en {1}","{0}が{1}にマーカーを置きました","{0}님이 {1}에 위치를 표시했습니다","{0} ставит метку: {1}","{0} 在{1}标记了一个位置","{0} 在{1}標記了一個位置"}},
        {"Reunido com {0}",new string[]{"Reunido com {0}","Regrouped with {0}","Regroupé avec {0}","Riunito a {0}","Zu {0} gereist","Reunido con {0}","{0}と合流しました","{0}님과 합류했습니다","Вы рядом с {0}","已与{0}会合","已與{0}會合"}},
        {"Nenhum parceiro nesta área",new string[]{"Nenhum parceiro nesta área","No partner in this area","Aucun partenaire dans cette zone","Nessun compagno in quest'area","Kein Partner in diesem Bereich","Ningún compañero en esta zona","このエリアに仲間はいません","이 지역에 동료가 없습니다","В этой зоне нет напарников","此区域没有队友","此區域沒有隊友"}},
        {"Reunir disponível em {0} s",new string[]{"Reunir disponível em {0} s","Regroup available in {0} s","Regroupement dans {0} s","Riunione disponibile tra {0} s","Sammeln in {0} s verfügbar","Reunir disponible en {0} s","合流まで{0}秒","{0}초 후 합류 가능","Сбор через {0} с","{0} 秒后可会合","{0} 秒後可會合"}},
        {"Reunir está desativado nas opções.",new string[]{"Reunir está desativado nas opções.","Regroup is disabled in the settings.","Le regroupement est désactivé dans les options.","La riunione è disattivata nelle opzioni.","Sammeln ist in den Optionen deaktiviert.","Reunir está desactivado en las opciones.","合流は設定で無効になっています。","합류가 설정에서 비활성화되어 있습니다.","Сбор отключён в настройках.","会合已在设置中关闭。","會合已在設定中關閉。"}},
        {"Nesta área",new string[]{"Nesta área","Here","Ici","Qui","Hier","Aquí","同じエリア","같은 지역","Рядом","同一区域","同一區域"}},
        {"Você",new string[]{"Você","You","Vous","Tu","Du","Tú","あなた","나","Вы","你","你"}},
        {"Pular cena: {0}/{1} votos",new string[]{"Pular cena: {0}/{1} votos","Skip scene: {0}/{1} votes","Passer la scène : {0}/{1} votes","Salta scena: {0}/{1} voti","Szene überspringen: {0}/{1} Stimmen","Saltar escena: {0}/{1} votos","スキップ投票：{0}/{1}","장면 건너뛰기: {0}/{1}표","Пропуск сцены: {0}/{1} голосов","跳过过场：{0}/{1} 票","跳過過場：{0}/{1} 票"}},
        {"{0} votou para pular a cena",new string[]{"{0} votou para pular a cena","{0} voted to skip the scene","{0} a voté pour passer la scène","{0} ha votato per saltare la scena","{0} will die Szene überspringen","{0} votó para saltar la escena","{0}がスキップに投票しました","{0}님이 장면 건너뛰기에 투표했습니다","{0} голосует за пропуск сцены","{0} 投票跳过过场","{0} 投票跳過過場"}},
        {"Aguardando o grupo para a luta: {0}/{1}",new string[]{"Aguardando o grupo para a luta: {0}/{1}","Waiting for the group to fight: {0}/{1}","En attente du groupe pour le combat : {0}/{1}","In attesa del gruppo per la battaglia: {0}/{1}","Warte auf die Gruppe für den Kampf: {0}/{1}","Esperando al grupo para la pelea: {0}/{1}","戦闘のためグループを待っています：{0}/{1}","전투를 위해 그룹을 기다리는 중: {0}/{1}","Ждём группу для боя: {0}/{1}","等待队伍开战：{0}/{1}","等待隊伍開戰：{0}/{1}"}},
        {"Todos chegaram. Que comece a luta!",new string[]{"Todos chegaram. Que comece a luta!","Everyone is here. Let the fight begin!","Tout le monde est là. Que le combat commence !","Ci sono tutti. Che la battaglia abbia inizio!","Alle sind da. Der Kampf beginnt!","Ya llegaron todos. ¡Que empiece la pelea!","全員そろいました。戦闘開始！","모두 도착했습니다. 전투 시작!","Все на месте. Бой начинается!","全员到齐，战斗开始！","全員到齊，戰鬥開始！"}},
        {"Agora tudo é do grupo: portas, alavancas e paredes abrem para todos, inimigos mortos morrem para todos e o chefe tem uma só barra de vida. Arenas e chefes esperam o grupo inteiro chegar.",new string[]{"Agora tudo é do grupo: portas, alavancas e paredes abrem para todos, inimigos mortos morrem para todos e o chefe tem uma só barra de vida. Arenas e chefes esperam o grupo inteiro chegar.","Now everything belongs to the group: doors, levers and walls open for everyone, slain enemies die for everyone and bosses share one health bar. Arenas and bosses wait for the whole group.","Désormais tout est partagé : portes, leviers et murs s'ouvrent pour tous, les ennemis vaincus meurent pour tous et les boss ont une seule barre de vie. Arènes et boss attendent tout le groupe.","Ora tutto è del gruppo: porte, leve e muri si aprono per tutti, i nemici uccisi muoiono per tutti e i boss hanno un'unica barra della vita. Arene e boss aspettano tutto il gruppo.","Jetzt gehört alles der Gruppe: Türen, Hebel und Wände öffnen sich für alle, besiegte Gegner sterben für alle und Bosse teilen sich eine Lebensleiste. Arenen und Bosse warten auf die ganze Gruppe.","Ahora todo es del grupo: puertas, palancas y muros se abren para todos, los enemigos vencidos mueren para todos y los jefes comparten una barra de vida. Arenas y jefes esperan a todo el grupo.","扉・レバー・壁は全員に開き、倒した敵は全員の世界で倒れ、ボスの体力は共有されます。アリーナとボス戦はグループ全員の到着を待ちます。","이제 모든 것이 그룹의 것입니다. 문, 레버, 벽이 모두에게 열리고, 쓰러뜨린 적은 모두에게서 사라지며, 보스는 체력 바를 공유합니다. 아레나와 보스전은 그룹 전원을 기다립니다.","Теперь всё общее: двери, рычаги и стены открываются для всех, убитые враги погибают у всех, а у боссов одна полоса здоровья. Арены и боссы ждут всю группу.","现在一切都属于队伍：门、拉杆和墙对所有人开启，被击败的敌人对所有人消失，首领共享一条血条。竞技场和首领战会等待全队到齐。","現在一切都屬於隊伍：門、拉桿和牆對所有人開啟，被擊敗的敵人對所有人消失，首領共享一條血條。競技場和首領戰會等待全隊到齊。"}},
    };
    static readonly string[] langs={"PT","EN","FR","IT","DE","ES","JA","KO","RU","ZH","ZH_TW"};
    static int languageIndex=1;
    static MethodInfo currentLanguage;
    static string L(string s){string[] row;return s!=null && words.TryGetValue(s,out row)?row[languageIndex]:s;}
    void ReadLanguage(){
        if(currentLanguage==null)return;
        string code=Convert.ToString(currentLanguage.Invoke(null,null)).ToUpperInvariant();
        int index=Array.IndexOf(langs,code);
        if(index<0){int split=code.IndexOf('_');if(split>0)index=Array.IndexOf(langs,code.Substring(0,split));}
        languageIndex=index<0?1:index;
    }
    static bool HideCreate(Component __instance){
        __instance.gameObject.SetActive(false);return false;
    }
    static void LocalSetting(ref string __result){__result=L(__result);}
    static IEnumerable<CodeInstruction> LocalLiterals(IEnumerable<CodeInstruction> instructions){
        foreach(var i in instructions){
            yield return i;
            if(i.opcode==OpCodes.Ldstr && words.ContainsKey((string)i.operand))
                yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(Dupla),"L"));
        }
    }
    void InstallTitle(Harmony h){
        var lang=AccessTools.TypeByName("TeamCherry.Localization.Language");
        if(lang!=null)currentLanguage=AccessTools.Method(lang,"CurrentLanguage",Type.EmptyTypes);
        ReadLanguage();
        var create=AccessTools.TypeByName("SilksongMultiplayer.CreateLobbyButton");
        if(create!=null)Hook(h,create,"Update","HideCreate",null);
        foreach(var name in new[]{"InviteLobbyButton.Update","NetworkStatsUI.Refresh","NetworkStatsUI.AppendTransport","NetworkStatsUI.FormatLine","RuntimeFeedbackUI.CreateUI","RuntimeFeedbackUI.Submit","PlayerNetworkSync.Update","RoomManager.OnJoinRequested","RoomManager.OnLobbyCreated","RoomManager.OnLobbyEntered","RoomManager.OnLobbyChatUpdate"}){
            var parts=name.Split('.');var t=roomType.Assembly.GetType("SilksongMultiplayer."+parts[0])??roomType.Assembly.GetType(parts[0]);
            var m=t==null?null:AccessTools.Method(t,parts[1]);if(m!=null)h.Patch(m,transpiler:new HarmonyMethod(typeof(Dupla),"LocalLiterals"));
        }
        foreach(var t in AccessTools.GetTypesFromAssembly(roomType.Assembly).Where(x=>x.Name.StartsWith("<SendFeedbackCo>") || x.Name.StartsWith("<LoadCo>"))){
            var m=AccessTools.DeclaredMethod(t,"MoveNext");if(m!=null)h.Patch(m,transpiler:new HarmonyMethod(typeof(Dupla),"LocalLiterals"));
        }
        foreach(var typeName in new[]{"ConfigurationManager.ConfigurationManager","ConfigurationManager.SettingFieldDrawer"}){
            var t=AccessTools.TypeByName(typeName);if(t==null)continue;
            foreach(var name in new[]{"OnGUI","SettingsWindow","DrawTips","DrawWindowHeader","DrawSingleSetting","DrawKeyCode","DrawKeyboardShortcut"}){
                var method=AccessTools.DeclaredMethod(t,name);if(method!=null)h.Patch(method,transpiler:new HarmonyMethod(typeof(Dupla),"LocalLiterals"));
            }
        }
        var settings=AccessTools.TypeByName("ConfigurationManager.SettingEntryBase");
        if(settings!=null)foreach(var prop in new[]{"Category","Description","DispName"}){
            var get=AccessTools.PropertyGetter(settings,prop);
            if(get!=null && get.ReturnType==typeof(string))h.Patch(get,postfix:new HarmonyMethod(typeof(Dupla),"LocalSetting"));
        }
    }

    GameObject news;
    Text newsTitle,newsBody,entryTitle,testActionText;
    static Text NewsLine(RectTransform parent,Font font,float bottom,float top,int size,Color color){
        var go=new GameObject("Text",typeof(RectTransform),typeof(CanvasRenderer),typeof(Text));
        var r=(RectTransform)go.transform;r.SetParent(parent,false);
        r.anchorMin=new Vector2(.065f,bottom);r.anchorMax=new Vector2(.955f,top);r.offsetMin=r.offsetMax=Vector2.zero;
        var t=go.GetComponent<Text>();t.font=font;t.color=color;t.raycastTarget=false;
        t.alignment=TextAnchor.MiddleLeft;t.resizeTextForBestFit=true;t.resizeTextMinSize=10;t.resizeTextMaxSize=size;t.fontSize=size;
        return t;
    }
    void RefreshTitle(){
        if(!entryTitle)entryTitle=entry.GetComponentInChildren<Text>(true);
        if(entryTitle){entryTitle.text=L("Campanhas em dupla");entryTitle.font=modelText.font;}
        if(!news){
            var canvas=startRow.GetComponentInParent<Canvas>();if(!canvas)return;
            news=new GameObject("Multiplayer • Release",typeof(RectTransform),typeof(CanvasRenderer),typeof(Image));
            var r=(RectTransform)news.transform;r.SetParent(canvas.rootCanvas.transform,false);
            r.anchorMin=new Vector2(.018f,.69f);r.anchorMax=new Vector2(.29f,.971f);r.offsetMin=r.offsetMax=Vector2.zero;
            var background=news.GetComponent<Image>();background.color=new Color(.028f,.035f,.065f,.78f);background.raycastTarget=false;
            var rule=new GameObject("Rule",typeof(RectTransform),typeof(CanvasRenderer),typeof(Image));
            var rr=(RectTransform)rule.transform;rr.SetParent(r,false);rr.anchorMin=new Vector2(.065f,.77f);rr.anchorMax=new Vector2(.94f,.77f);
            rr.sizeDelta=new Vector2(0,1);rr.anchoredPosition=Vector2.zero;
            var line=rule.GetComponent<Image>();line.color=new Color(.76f,.68f,.52f,.75f);line.raycastTarget=false;
            newsTitle=NewsLine(r,modelText.font,.78f,.98f,25,new Color(.94f,.87f,.73f));
            newsBody=NewsLine(r,modelText.font,.26f,.74f,21,Color.white);
            var action=new GameObject("Local bot test",typeof(RectTransform),typeof(CanvasRenderer),typeof(Image),typeof(Button));
            var rect=(RectTransform)action.transform;rect.SetParent(r,false);
            rect.anchorMin=new Vector2(.065f,.04f);rect.anchorMax=new Vector2(.94f,.24f);
            rect.offsetMin=rect.offsetMax=Vector2.zero;
            var surface=action.GetComponent<Image>();surface.color=new Color(.28f,.26f,.24f,.96f);
            var button=action.GetComponent<Button>();button.targetGraphic=surface;
            button.onClick.AddListener(OpenTest);
            testActionText=NewsLine(rect,modelText.font,.04f,.96f,21,Color.white);
            testActionText.alignment=TextAnchor.MiddleCenter;
        }
        news.SetActive(startRow.isActiveAndEnabled && startRow.IsInteractable() && !duoPage);
        newsTitle.font=newsBody.font=modelText.font;
        newsTitle.text=L("Novidades")+"   ·   Multiplayer "+Info.Metadata.Version.ToString(3);
        testActionText.font=modelText.font;testActionText.text=L("Teste local com bot");
        newsBody.text=L("Agora tudo é do grupo: portas, alavancas e paredes abrem para todos, inimigos mortos morrem para todos e o chefe tem uma só barra de vida. Arenas e chefes esperam o grupo inteiro chegar.");
    }
}
