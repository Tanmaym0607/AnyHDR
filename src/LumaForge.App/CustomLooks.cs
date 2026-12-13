using System.Windows;
using LumaForge.Core;
namespace LumaForge.App;

public partial class MainWindow
{
    readonly Dictionary<string,ToneSettings> Looks=new(StringComparer.OrdinalIgnoreCase);
    ToneSettings? draftLook;

    void RefreshLooks(){
        bool prior=initializing;
        initializing=true;
        Looks.Clear();
        foreach(var pair in TonePresets.Choices)
            if(!Preferences.HiddenLooks.Contains(pair.Key))Looks.Add(pair.Key,pair.Value);
        foreach(var pair in Preferences.CustomLooks)Looks.TryAdd(pair.Key,pair.Value);
        PresetPicker.ItemsSource=Looks.Keys.Append("Custom").ToArray();
        initializing=prior;
    }
    void SyncLook(ToneSettings tone){
        string? name=PresetPicker.SelectedItem as string;
        if(draftLook==tone)name="Custom";
        else if(name==null||!Looks.TryGetValue(name,out var saved)||saved!=tone){
            draftLook=null;
            name=Looks.FirstOrDefault(pair=>pair.Value==tone).Key??"Custom";
        }
        PresetPicker.SelectedItem=name;
        bool custom=name=="Custom"||Preferences.CustomLooks.ContainsKey(name);
        DeleteLookButton.IsEnabled=name!="Custom";
        Grade.Visibility=AdaptScene.Visibility=custom?Visibility.Collapsed:Visibility.Visible;
        CustomBase.Visibility=custom&&!NativeView?Visibility.Visible:Visibility.Collapsed;
    }
    void NewLook(object sender,RoutedEventArgs e){
        draftLook=CurrentTone();
        UpdateLabels();
        LookName.Text=NextLookName();
        LookName.Focus();
        LookName.SelectAll();
    }
    string NextLookName(){
        int number=1;
        while(Looks.ContainsKey("Custom "+number))number++;
        return "Custom "+number;
    }
    void CustomCurve(object sender,RoutedEventArgs e){
        SetTone(CurrentTone() with{Gamma=GammaSlider.Value});
        ApplyTone();
        GameNumber.Focus();
        GameNumber.SelectAll();
    }
    void SaveLook(object sender,RoutedEventArgs e){
        var name=LookName.Text.Trim();
        if(name.Length==0)name=NextLookName();
        if(Looks.ContainsKey(name)||TonePresets.Choices.Keys.Append("Custom").Contains(name,StringComparer.OrdinalIgnoreCase)){
            Status.Text="Choose a different preset name.";
            return;
        }
        Preferences.CustomLooks.Add(name,CurrentTone().Validate());
        draftLook=null;
        RefreshLooks();
        PresetPicker.SelectedItem=name;
        LookName.Clear();
        Save();
    }
    void DeleteLook(object sender,RoutedEventArgs e){
        if(PresetPicker.SelectedItem is not string name||name=="Custom")return;
        if(!Preferences.CustomLooks.Remove(name))Preferences.HiddenLooks.Add(name);
        draftLook=CurrentTone();
        RefreshLooks();
        UpdateLabels();
        Save();
    }
}
