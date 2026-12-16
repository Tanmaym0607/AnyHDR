using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using LumaForge.Core;
using LumaForge.Engine;

namespace LumaForge.App;

public partial class MainWindow {
    int menuId;
    bool menuOpen, menuRegistrationAttempted;
    nint menuTarget;
    void FollowMenuTarget(){
        nint target=targetWindow!=0?targetWindow:(RunningApps.SelectedItem as RunningApp)?.Handle??0;
        if(menuOpen&&menuTarget!=0&&PresentationWindow.IsWindow(menuTarget)&&IsActive)target=menuTarget;
        bool focused=!paused&&!patternMode&&target!=0&&(PresentationWindow.GetForegroundWindow()==target||menuOpen&&IsActive);
        // Leave ReShade's default menu key available when it owns game rendering.
        if(focused&&Preferences.MenuKey.Equals("Home",StringComparison.OrdinalIgnoreCase)&&
            (advancedSession.Pid!=0||RunningApps.SelectedItem is RunningApp app&&inspector.Check(app.Path).ExternalHdr))
            focused=false;
        menuTarget=target;
        UpdateMenuShortcut(focused);
    }
    void ToggleGameMenu(){
        if(menuTarget==0)return;
        if(menuOpen&&IsActive){
            menuOpen=false;
            Hide();
            if(PresentationWindow.IsWindow(menuTarget))PresentationWindow.SetForegroundWindow(menuTarget);
        }else if(PresentationWindow.GetForegroundWindow()==menuTarget){
            menuOpen=true;
            RestoreWindow();
        }
    }
    void ReleaseMenuShortcut(){
        if(menuId!=0)UnregisterHotKey(new WindowInteropHelper(this).Handle,menuId);
        menuId=0;
        menuRegistrationAttempted=false;
    }
    int RegisterMenu(nint hwnd,string text){
        Key key;
        ModifierKeys modifiers=ModifierKeys.None;
        if(!Enum.TryParse(text,true,out key)||!Enum.IsDefined(key)){
            var gesture=new KeyGestureConverter().ConvertFromInvariantString(text) as KeyGesture
                ??throw new ArgumentException("Choose a valid menu shortcut.");
            key=gesture.Key;
            modifiers=gesture.Modifiers;
        }
        if(key is Key.None or Key.F12)throw new ArgumentException("Choose a menu key other than F12.");
        int id=++nextId;
        if(!RegisterHotKey(hwnd,id,0x4000|(uint)modifiers,(uint)KeyInterop.VirtualKeyFromKey(key)))
            throw new ArgumentException("Menu shortcut is already in use.");
        return id;
    }
    void UpdateMenuShortcut(bool gameFocused){
        if(!gameFocused){ReleaseMenuShortcut();return;}
        if(menuRegistrationAttempted)return;
        menuRegistrationAttempted=true;
        try{menuId=RegisterMenu(new WindowInteropHelper(this).Handle,Preferences.MenuKey);}
        catch(Exception ex){Status.Text=ex.Message;}
    }
    void ApplyMenuBinding(nint hwnd){
        string text=MenuField.Text.Trim();
        if(menuId!=0&&text==Preferences.MenuKey)return;
        try{
            if(registered.Values.Contains(text,StringComparer.OrdinalIgnoreCase))throw new ArgumentException("Menu shortcut is already in use.");
            int candidate=RegisterMenu(hwnd,text);
            bool active=menuId!=0;
            ReleaseMenuShortcut();
            if(active){menuId=candidate;menuRegistrationAttempted=true;}
            else UnregisterHotKey(hwnd,candidate);
            Preferences.MenuKey=text;
        }catch(Exception ex){Status.Text=ex.Message;MenuField.Text=Preferences.MenuKey;}
    }
    void ResetMenuKey(object sender,RoutedEventArgs e){MenuField.Text="Home";ApplyMenuBinding(new WindowInteropHelper(this).Handle);Save();ShortcutLabel.Text=$"Menu {Preferences.MenuKey} · Restore {Preferences.EmergencyKey} · Toggle {Preferences.ToggleKey}";}
    void GameOptionsChanged(object sender,RoutedEventArgs e){
        if(initializing)return;
        try{
            Preferences.SyncWindows=SyncWindows.IsChecked==true;
            Save();
        }catch(Exception ex){Report(ex);}
    }
    void SetProfileAllowed(object sender,RoutedEventArgs e){
        if(sender is not System.Windows.Controls.CheckBox {DataContext:Choice {Profile:GameProfile profile}} toggle)return;
        profile.ConversionAllowed=toggle.IsChecked==true;
        if(!profile.ConversionAllowed&&activeProfile==profile)Stop();
        Save();
    }
    void ResetActionKey(object sender,RoutedEventArgs e){
        var defaults=new Settings();
        var scope=((System.Windows.Controls.Button)sender).Tag as string;
        // Leave any uncommitted edits to other shortcut fields alone.
        var emergency=EmergencyField.Text;var toggle=ToggleField.Text;var menu=MenuField.Text;
        var cycle=CycleField.Text;
        EmergencyField.Text=scope=="Emergency"?defaults.EmergencyKey:Preferences.EmergencyKey;
        ToggleField.Text=scope=="Toggle"?defaults.ToggleKey:Preferences.ToggleKey;
        CycleField.Text=scope=="Cycle"?defaults.CycleKey:Preferences.CycleKey;
        MenuField.Text=Preferences.MenuKey;
        ApplyKeys(sender,e);
        EmergencyField.Text=scope=="Emergency"?Preferences.EmergencyKey:emergency;
        ToggleField.Text=scope=="Toggle"?Preferences.ToggleKey:toggle;
        CycleField.Text=scope=="Cycle"?Preferences.CycleKey:cycle;
        MenuField.Text=menu;
    }
    void DesktopEnabledChanged(object sender,RoutedEventArgs e){
        if(display==null)return;
        if(DesktopEnabled.IsChecked==true){
            Preferences.DisabledDesktopDisplays.Remove(DisplayKey);
            if(SelectedDesktop==0){SelectDesktop(2.2);return;}
        }else Preferences.DisabledDesktopDisplays.Add(DisplayKey);
        desktop.Invalidate();SyncDesktop();ApplyDesktop();Save();
    }
    void PageChanged(object sender,SelectionChangedEventArgs e){
        if(initializing||!ReferenceEquals(e.OriginalSource,Pages))return;
        if(Pages.SelectedItem==RecordingPage){FindRecorders();RefreshRecording();return;}
        if(engine!=null)return;
        if(Pages.SelectedItem==ProfilesPage&&SelectedProfile is {} profile)SetTone(profile.Tone);
        if(Pages.SelectedItem==GamePage){
            selectedTuningWindow=0;
            if(RunningApps.SelectedItem is RunningApp)RunningAppChanged(sender,e);
            else SetTone(Preferences.Tone);
        }
    }
    void SearchProfiles(object sender,TextChangedEventArgs e){
        if(Profiles?.ItemsSource==null)return;
        Profiles.Items.Filter=item=>item is Choice row&&row.Name.Contains(ProfileSearch.Text.Trim(),StringComparison.OrdinalIgnoreCase);
    }
}
