using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using MoonSharp.Interpreter;
using MoonSharp.Interpreter.Loaders;

namespace JellBell.Scripting;

public enum LuaScriptOrigin { LocalAuthored, Store, Imported, Downloaded }
public enum LuaPhase { Start, Update }
public enum LuaCommandKind { Translate, Rotate, Color }
public sealed record LuaEntity(string Id, string Name);
public sealed record LuaCommand(LuaCommandKind Kind, string EntityId, double X, double Y, double Z);
public sealed record LuaResult(bool Success, IReadOnlyList<LuaCommand> Commands, string? Error);

public static class LuaSceneScript
{
    public const int MaxSourceBytes=8192, MaxEntities=4096, MaxCommands=32;
    private const int MaxTokens=768, MaxNesting=24, InstructionSlice=256, MaxSlices=24;
    private static readonly TimeSpan TimeBudget=TimeSpan.FromMilliseconds(60);

    // A fresh interpreter per callback bounds lifetime allocation and makes script state nonpersistent.
    public static LuaResult Run(string source,LuaScriptOrigin origin,bool optedIn,LuaPhase phase,
        IReadOnlyList<LuaEntity> entities,double deltaSeconds)
    {
        if(origin!=LuaScriptOrigin.LocalAuthored||!optedIn)return Fail("Only explicitly enabled, reviewed local scripts may run.");
        if(phase is not (LuaPhase.Start or LuaPhase.Update)||entities is null||entities.Count>MaxEntities||
           !double.IsFinite(deltaSeconds)||deltaSeconds<0||deltaSeconds>0.25)
            return Fail("Scene script input exceeds a runtime limit.");
        if(!CheckSource(source,out var problem))return Fail(problem);
        var commands=new List<LuaCommand>(MaxCommands);
        var ids=new Dictionary<string,int>(StringComparer.Ordinal);
        var names=new Dictionary<string,int>(StringComparer.Ordinal);
        var stableIds=new string[entities.Count];
        for(var i=0;i<entities.Count;i++)
        {
            var e=entities[i];
            if(e is null||string.IsNullOrEmpty(e.Id)||e.Id.Length>128||e.Name is null||e.Name.Length>128||!ids.TryAdd(e.Id,i))
                return Fail("The scene contains an invalid or duplicate entity ID.");
            stableIds[i]=e.Id;
            if(!names.TryAdd(e.Name,i))names[e.Name]=-1;
        }

        var script=new Script(CoreModules.None);
        script.Options.ScriptLoader=new DenyFileLoader();
        bool active=false;
        script.Globals["scene_find"]=DynValue.NewCallback((_,args)=>
        {
            if(!active||args.Count!=1||args[0].Type!=DataType.String||args[0].String.Length>128)
                throw new ScriptRuntimeException("scene_find requires a bounded entity ID or name within start/update.");
            var key=args[0].String;
            var found=ids.TryGetValue(key,out int id)?id:names.GetValueOrDefault(key,-1);
            return found<0?DynValue.Nil:DynValue.NewNumber(found+1);
        });
        script.Globals["scene_translate"]=Command(LuaCommandKind.Translate,-25,25);
        script.Globals["scene_rotate"]=Command(LuaCommandKind.Rotate,-180,180);
        script.Globals["scene_color"]=Command(LuaCommandKind.Color,0,1);

        DynValue Command(LuaCommandKind kind,double min,double max)=>DynValue.NewCallback((_,args)=>
        {
            if(!active||args.Count!=4||commands.Count>=MaxCommands)
                throw new ScriptRuntimeException("Scene commands are limited to 32 calls per start/update.");
            double handle=Read(args[0],1,entities.Count);
            if(handle!=Math.Truncate(handle))throw new ScriptRuntimeException("Invalid entity handle.");
            commands.Add(new(kind,stableIds[(int)handle-1],Read(args[1],min,max),Read(args[2],min,max),Read(args[3],min,max)));
            return DynValue.Nil;
        });
        try
        {
            // Leading comment forces the source parser, never MoonSharp's encoded-bytecode branch.
            var chunk=script.LoadString("-- JellBell source\n"+source,null,"local-scene.lua");
            var clock=Stopwatch.StartNew();
            var slices=0;
            bool RunBudgeted(DynValue code,params DynValue[] args)
            {
                var co=script.CreateCoroutine(code).Coroutine;
                co.AutoYieldCounter=InstructionSlice;
                while(slices++<MaxSlices&&clock.Elapsed<=TimeBudget)
                {
                    co.Resume(args);
                    if(co.State==CoroutineState.Dead)return clock.Elapsed<=TimeBudget;
                    args=Array.Empty<DynValue>();
                }
                return false;
            }
            if(!RunBudgeted(chunk))return Fail("Lua script exceeded its execution budget.");
            var hook=script.Globals.Get(phase==LuaPhase.Start?"start":"update");
            if(hook.Type==DataType.Nil||hook.Type==DataType.Void)return new(true,Array.Empty<LuaCommand>(),null);
            if(hook.Type!=DataType.Function)return Fail("The selected Lua hook is not a function.");
            active=true;
            var okay=phase==LuaPhase.Start?RunBudgeted(hook):RunBudgeted(hook,DynValue.NewNumber(deltaSeconds));
            return okay?new(true,commands.ToArray(),null):Fail("Lua script exceeded its execution budget.");
        }
        catch(InterpreterException error)
        {
            var reason=error.DecoratedMessage??error.Message;
            return Fail(reason.Length>500?reason[..500]:reason);
        }
    }
    private static LuaResult Fail(string error)=>new(false,Array.Empty<LuaCommand>(),error);
    private static double Read(DynValue value,double min,double max)
    {
        if(value.Type!=DataType.Number||!double.IsFinite(value.Number)||value.Number<min||value.Number>max)
            throw new ScriptRuntimeException("A scene argument is not a finite in-range number.");
        return value.Number;
    }

    // Reject allocation amplifiers before handing text to the real Lua parser. This preflight
    // is conservative and is not intended as a general-purpose security boundary.
    private static bool CheckSource(string source,out string error)
    {
        error="Lua source is empty, oversized, or uses unsupported scene-script syntax.";
        if(string.IsNullOrWhiteSpace(source)||source.Length>MaxSourceBytes||
           Encoding.UTF8.GetByteCount(source)>MaxSourceBytes||source.Contains('\0'))return false;
        int tokens=0,nesting=0,blocks=0;
        for(int i=0;i<source.Length;)
        {
            char c=source[i];
            if(char.IsWhiteSpace(c)){i++;continue;}
            if(++tokens>MaxTokens)return false;
            if(c=='-'&&i+1<source.Length&&source[i+1]=='-')
            {
                i+=2;
                if(i<source.Length&&source[i]=='[')return false; // Only line comments in v1.
                while(i<source.Length&&source[i] is not ('\r' or '\n'))i++;
                continue;
            }
            if(c is '\'' or '"')
            {
                char quote=c;
                int start=++i;
                while(i<source.Length&&source[i]!=quote)
                {
                    if(source[i]=='\\')i++;
                    i++;
                    if(i-start>256)return false;
                }
                if(i>=source.Length)return false;
                i++;continue;
            }
            if(c is '{' or '}' or '[' or ']')return false; // No table or index syntax, long strings, or dynamic globals.
            if(c=='.'&&i+1<source.Length&&source[i+1]=='.')return false; // No string concatenation.
            if(c=='('&&++nesting>MaxNesting)return false;
            if(c==')'&&--nesting<0)return false;
            if(char.IsLetter(c)||c=='_')
            {
                int start=i++;
                while(i<source.Length&&(char.IsLetterOrDigit(source[i])||source[i]=='_'))i++;
                string word=source[start..i];
                if(word=="_ENV")return false;
                if(word is "function" or "if" or "do" or "repeat")
                { if(++blocks>MaxNesting)return false; }
                else if(word is "end" or "until") blocks--;
                continue;
            }
            i++;
        }
        return nesting==0;
    }

    private sealed class DenyFileLoader:ScriptLoaderBase
    {
        public override bool ScriptFileExists(string name)=>false;
        public override object LoadFile(string file,Table globalContext)=>throw new ScriptRuntimeException("File loading is not available.");
    }
}
