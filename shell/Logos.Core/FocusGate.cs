namespace Logos.Core;

// editable-focus gate, pure decision logic. the module
// probes the focused element via ui automation (plus the
// win32 caret) and hands the facts here; this decides
// whether a take may fire / text may insert. three
// verdicts, because uia coverage is uneven: games,
// terminals, and custom editors often expose a pane or
// nothing at all, and treating "unknown" as "not
// editable" would break dictation into exactly the
// places it works today. so the default mode blocks
// only confidently non-editable focus (a button, a
// list, a read-only field) and lets uncertain focus
// through — today's behavior. strict mode is opt-in
// for oz to try once the verdicts have device miles:
// uncertain blocks too.
public enum FocusVerdict
{
    Editable,
    NotEditable,
    Uncertain,
}

public enum FocusGateMode
{
    Off,    // never gate; pre-gate behavior
    Known,  // block confidently non-editable only
    Strict, // block anything not confidently editable
}

// facts from one focus probe. nullable where the probe
// could not read the property; ProbeFailed covers uia
// throwing, timing out, or returning no element.
public sealed record FocusFacts(
    string ControlType,
    string ClassName,
    bool? IsEnabled,
    bool HasValuePattern,
    bool? ValueIsReadOnly,
    bool HasTextPattern,
    bool HasCaret,
    bool ProbeFailed)
{
    public static FocusFacts Failed() => new(
        "", "", null, false, null, false, false, true);
}

public sealed record FocusDecision(
    FocusVerdict Verdict, string Reason);

public static class FocusGate
{
    // control types that never take typed text. pane /
    // window / custom / group are deliberately absent:
    // they are what uia says about apps it cannot see
    // into, which is uncertainty, not evidence.
    private static readonly HashSet<string> NonEditableTypes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "Button", "CheckBox", "RadioButton",
            "Hyperlink", "Image", "List", "ListItem",
            "Menu", "MenuItem", "MenuBar", "Tab",
            "TabItem", "Tree", "TreeItem", "Slider",
            "ProgressBar", "ScrollBar", "Separator",
            "ToolBar", "StatusBar", "TitleBar", "Thumb",
            "SplitButton", "DataGrid", "DataItem",
            "Header", "HeaderItem", "Calendar", "Text",
            "ToolTip",
        };

    // window classes that are text editors even when uia
    // reports something vaguer. console windows take
    // typed text and ctrl+v paste; scintilla is an
    // editor surface (read-only scintilla exists, named
    // risk, value-pattern read-only above wins when uia
    // exposes it).
    private static bool IsEditorClass(string className) =>
        className.Equals("Edit",
            StringComparison.OrdinalIgnoreCase)
        || className.StartsWith("RichEdit",
            StringComparison.OrdinalIgnoreCase)
        || className.Equals("RICHEDIT50W",
            StringComparison.OrdinalIgnoreCase)
        || className.Equals("Scintilla",
            StringComparison.OrdinalIgnoreCase)
        || className.Equals("ConsoleWindowClass",
            StringComparison.OrdinalIgnoreCase);

    public static FocusDecision Classify(FocusFacts facts)
    {
        if (facts.ProbeFailed)
            return new(FocusVerdict.Uncertain,
                "focus probe failed");
        var type = NormalizeType(facts.ControlType);
        if (facts.IsEnabled == false)
            return new(FocusVerdict.NotEditable,
                "focused " + Name(type) + " is disabled");
        // a writable value pattern is the strongest
        // editable signal uia offers; read-only value is
        // the strongest non-editable one (read-only edit
        // fields still show a caret, so this outranks
        // the caret check below).
        if (facts.HasValuePattern
            && facts.ValueIsReadOnly == false)
            return new(FocusVerdict.Editable,
                Name(type) + " accepts a value");
        if (facts.HasValuePattern
            && facts.ValueIsReadOnly == true)
            return new(FocusVerdict.NotEditable,
                Name(type) + " is read-only");
        if (type.Equals("Edit",
                StringComparison.OrdinalIgnoreCase))
            return new(FocusVerdict.Editable,
                "edit field");
        if (IsEditorClass(facts.ClassName ?? ""))
            return new(FocusVerdict.Editable,
                facts.ClassName + " editor surface");
        // a live caret in the foreground thread means
        // something is accepting typed text, whatever
        // uia called the element.
        if (facts.HasCaret)
            return new(FocusVerdict.Editable,
                "text caret present");
        if (NonEditableTypes.Contains(type))
            return new(FocusVerdict.NotEditable,
                Name(type) + " does not take text");
        // document (word vs pdf viewer vs browser page),
        // combobox (searchable or not), spinner, pane,
        // window, custom, group, no type at all: uia
        // cannot tell, and the fallback decides.
        return new(FocusVerdict.Uncertain,
            Name(type) + " editability unknown");
    }

    public static bool ShouldFire(
        FocusDecision decision, FocusGateMode mode) =>
        mode switch
        {
            FocusGateMode.Off => true,
            FocusGateMode.Strict =>
                decision.Verdict == FocusVerdict.Editable,
            _ => decision.Verdict
                != FocusVerdict.NotEditable,
        };

    // ini spelling: off | known | strict. anything else
    // (including missing) is the default, known — a
    // hand-edited ini must not take dictation down, and
    // must not silently disarm the gate either.
    public static FocusGateMode ParseMode(string value) =>
        (value ?? "").Trim().ToLowerInvariant() switch
        {
            "off" => FocusGateMode.Off,
            "strict" => FocusGateMode.Strict,
            _ => FocusGateMode.Known,
        };

    public static string ModeName(FocusGateMode mode) =>
        mode switch
        {
            FocusGateMode.Off => "off",
            FocusGateMode.Strict => "strict",
            _ => "known",
        };

    // uia programmatic names arrive as
    // "ControlType.Edit"; tests and other probes may
    // pass the bare name.
    private static string NormalizeType(string type)
    {
        type = (type ?? "").Trim();
        const string prefix = "ControlType.";
        return type.StartsWith(prefix,
                StringComparison.OrdinalIgnoreCase)
            ? type.Substring(prefix.Length)
            : type;
    }

    private static string Name(string type) =>
        type.Length == 0 ? "focus" : type.ToLowerInvariant();
}
