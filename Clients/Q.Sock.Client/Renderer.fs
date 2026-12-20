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

    let wrap children : IView =
        WrapPanel.create [WrapPanel.children children] :> IView

    let visibleField data field =
        let key=str "visibleWhenField" field
        let matches=str key (get "values" data)
        let targets=rows(get "visibleWhenValues" field)
        key="" || (if targets.IsEmpty then matches=str "visibleWhenValue" field else targets |> List.exists(fun x->x.ToString()=matches))

    let fieldViews data dispatch =
        let values=get "values" data
        [for f in rows(get "fields" data) |> List.filter(visibleField data) do
            let key=str "id" f
            let value=str key values
            let set v=dispatch "field" v f
            let label=str "label" f
            let opts=rows(get "options" f)
            match str "kind" f with
            | "hidden" | "timezone" -> ()
            | "checkbox" ->
                CheckBox.create [CheckBox.content label;CheckBox.isChecked (truth value); CheckBox.onClick(fun _->set(if truth value then "false" else "true"))] :> IView
            | "select" | "multiselect" as kind ->
                caption label
                let selected=rows(get key values) |> List.map string
                for opt in opts do
                    let id=str "value" opt
                    let active=if kind="select" then id=value else List.contains id selected
                    button ((if active then "✓ " else "○ ")+str "label" opt) (fun ()->set id)
            | kind ->
                caption label
                let raw=if kind="links" then rows(get key values) |> List.map string |> String.concat "\n" else value
                TextBox.create [
                    TextBox.text raw
                    TextBox.acceptsReturn ((kind = "links"))
                    TextBox.watermark (match kind with "date" -> "ГГГГ-ММ-ДД" | "time" -> "ЧЧ:ММ" | "links" -> "Каждая ссылка с новой строки" | _ -> str "placeholder" f)
                    TextBox.onTextChanged set
                ] :> IView]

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
                | "Row" -> wrap (children item)
                | "Fields" -> stack (fieldViews data dispatch)
                | "Audience" ->
                    let selected=rows(get "groups" (get "values" data)) |> List.map string
                    let excluded=rows(get "excludedUserIds" (get "values" data)) |> List.map string
                    let members=rows(get "groups" data) |> List.filter(fun g->List.contains (str "id" g) selected) |> List.collect(fun g->rows(get "members" g)) |> List.distinctBy(str "userId")
                    stack [
                        for group in rows(get "groups" data) do
                            let active=List.contains (str "id" group) selected
                            button ((if active then "✓ " else "○ ")+str "title" group) (fun ()->dispatch "group" "" group)
                        for person in members do
                            let off=List.contains (str "userId" person) excluded
                            button ((if off then "○ " else "✓ ")+str "name" person) (fun ()->dispatch "exclude" "" person)
                    ]
                | "Button" | "IconButton" -> button (if label="" then str "title" (get "current" player) else label) (fun () -> fire (read "value"))
                | "Slider" ->
                    let v=number "value" 0.
                    stack [caption label
                           Slider.create [Slider.width 148.; Slider.maximum (max 1. (number "max" 100.)); Slider.value v
                                          Slider.onValueChanged (fun n -> if abs(n-v)>0.001 then fire (n.ToString(Globalization.CultureInfo.InvariantCulture)))] :> IView]
                | "ProgressBar" -> ProgressBar.create [ProgressBar.maximum (max 1. (number "max" 100.));ProgressBar.value (number "value" 0.)] :> IView
                | "Input" -> TextBox.create [TextBox.watermark (read "label");TextBox.text (read "value");TextBox.onTextChanged fire] :> IView
                | "CheckBox" -> CheckBox.create [CheckBox.content label;CheckBox.isChecked (read "value"="true");CheckBox.onClick (fun _ -> fire (string (read "value"<>"true")))] :> IView
                | "List" | "Items" | "Gallery" | "Actions" | "Decorations" as kind ->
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
                                    button (str "label" a) (fun () -> dispatch ("action."+str "id" a) "" a)
                            ]
                        | c -> stack c) |> Seq.toList |> stack
                | "Toolbar" ->
                    wrap [
                        button "Все записи" (fun ()->dispatch "list" "library" null)
                        button "Избранное" (fun ()->dispatch "list" "saved" null)
                        button "Недавние" (fun ()->dispatch "list" "recent" null)
                        for group in rows(get "lists" data) do
                            button (str "title" group) (fun ()->dispatch "list" (str "id" group) null)
                    ]
                | "Search" ->
                    stack [
                        TextBox.create [TextBox.watermark "Название или исполнитель"; TextBox.text (str "query" data);TextBox.onTextChanged(fun v->dispatch "query" v null)] :> IView
                        button "Поиск" (fun ()->dispatch "search" "" null)
                        TextBox.create [TextBox.watermark "Название нового плейлиста";TextBox.text (str "newTitle" data);TextBox.onTextChanged(fun v->dispatch "newTitle" v null)] :> IView
                        button "Создать плейлист" (fun ()->dispatch "createList" "" null)
                    ]
                | "Results" ->
                    stack [
                        for row in rows(get "tracks" data) do
                            let saved=truth(str "saved" row)
                            button ("▶  "+str "artist" row+" — "+str "title" row+"   "+str "source" row) (fun ()->dispatch "play" "" row)
                            button (if saved then "Убрать из избранного" elif str "importKey" row<>"" then "Сохранить в общей библиотеке и избранном" else "В избранное") (fun ()->dispatch "save" "" row)
                            let lists=rows(get "lists" data) |> List.filter(fun l->truth(str "mine" l))
                            if saved && not lists.IsEmpty then
                                button "В плейлист" (fun ()->dispatch "pickList" (str "id" row) row)
                                if str "picker" data=str "id" row then
                                    for l in lists do
                                        let key=str "id" l
                                        button ((if key=str "listId" data then "Убрать из " else "Добавить в ")+str "title" l) (fun ()->dispatch "addToList" key row)
                        if truth(str "more" data) then button "Ещё" (fun ()->dispatch "more" "" null)
                    ]
                | "ScrollView" | "Column" | "Grid" | "Stack" | "Dialog" -> stack (children item)
                | _ -> caption label
        view 0 null root
