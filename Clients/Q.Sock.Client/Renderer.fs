namespace Q.Sock.Client

open System
open System.Text.Json.Nodes
open System.Text.RegularExpressions
open Avalonia.Controls
open Avalonia.Layout
open Avalonia.FuncUI.DSL
open Avalonia.FuncUI.Types
open Json

module Renderer =
    let caption label : IView =
        TextBlock.create [ TextBlock.text label; TextBlock.textWrapping Avalonia.Media.TextWrapping.Wrap ] :> IView

    let button (label:string) click : IView =
        Button.create [Button.content label; Button.onClick (fun _ -> click())] :> IView

    let stack children : IView =
        StackPanel.create [StackPanel.spacing 10.; StackPanel.children children] :> IView

    let bind (data:JsonNode) item player (pattern:string) =
        Regex.Replace(pattern,@"\{([a-zA-Z0-9_.]+)\}",MatchEvaluator(fun m ->
            let parts = m.Groups.[1].Value.Split('.')
            let root = match parts.[0] with "item" -> item | "player" -> player | "data" -> data | _ -> null
            match Array.fold (fun n key -> get key n) root parts.[1..] with
            | null -> ""
            | v -> v.ToString()))

    let render data player dispatch root =
        let mutable budget = 600
        let rec view depth item node : IView =
            let read key = bind data item player (str key node)
            let visible = read "visible"
            budget <- budget-1
            if depth>18 || budget<0 || (str "visible" node<>"" && (visible="" || visible="0" || visible.Equals("false",StringComparison.OrdinalIgnoreCase))) then stack []
            else
                let children i = get "children" node |> rows |> Seq.takeWhile(fun _ -> budget>0) |> Seq.map (view (depth+1) i) |> Seq.toList
                let label = ["text";"label";"icon";"value"] |> List.map read |> List.tryFind ((<>) "") |> Option.defaultValue ""
                let fire value = dispatch (read "action") value item
                let number key fallback = match Double.TryParse(read key,Globalization.CultureInfo.InvariantCulture) with true,n when Double.IsFinite n -> n | _ -> fallback
                match read "type" with
                | "Row" -> StackPanel.create [StackPanel.orientation Orientation.Horizontal; StackPanel.spacing 6.;StackPanel.children (children item)] :> IView
                | "Button" | "IconButton" -> button label (fun () -> fire (read "value"))
                | "Slider" -> Slider.create [Slider.maximum (max 1. (number "max" 100.)); Slider.value (number "value" 0.);Slider.onValueChanged (fun n -> fire (string n))] :> IView
                | "ProgressBar" -> ProgressBar.create [ProgressBar.maximum (max 1. (number "max" 100.));ProgressBar.value (number "value" 0.)] :> IView
                | "Input" -> TextBox.create [TextBox.watermark (read "label");TextBox.text (read "value");TextBox.onTextChanged fire] :> IView
                | "CheckBox" -> CheckBox.create [CheckBox.content label;CheckBox.isChecked (read "value"="true");CheckBox.onClick (fun _ -> fire (string (read "value"<>"true")))] :> IView
                | "List" | "Items" | "Gallery" | "Fields" | "Actions" | "Audience" | "Decorations" as kind ->
                    let path = (str "items" node).Trim('{','}').Split('.')
                    let source =
                        if path.[0]="" then get (kind.ToLowerInvariant()) data
                        else path |> Array.filter ((<>) "data") |> Array.fold (fun n k -> get k n) data
                    rows source |> Seq.truncate 100 |> Seq.takeWhile(fun _ -> budget>0) |> Seq.map(fun i ->
                        match children i with
                        | [] ->
                            let title = str "title" i + " " + str "label" i
                            if kind="Actions" then button title (fun () -> dispatch ("action."+str "id" i) "" i)
                            else stack [
                                caption title
                                caption (str "description" i)
                                for a in rows (get "actions" i) |> List.truncate 16 do
                                    if str "method" a="GET" then button (str "label" a) (fun () -> dispatch ("action."+str "id" a) "" a)
                            ]
                        | c -> stack c) |> Seq.toList |> stack
                | "Results" -> get "tracks" data |> rows |> List.map(fun row -> caption (str "artist" row+" — "+str "title" row)) |> stack
                | "ScrollView" | "Column" | "Grid" | "Stack" | "Dialog" -> stack (children item)
                | _ -> caption label
        view 0 null root
