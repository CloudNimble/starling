// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using System.Text;

namespace Starling.JsEngineBench;

/// <summary>
/// Builds a classic script shaped like a bundler's output: one arrow function
/// that wraps a table of module factories and a require function, then
/// requires every module. Each module defines helpers, a class and an object
/// of handlers, and runs a little top-level code. One module in eight is over
/// 16,384 characters, a size the compiler does not defer. Most function bodies
/// never run, as in a real bundle at start-up.
/// </summary>
public static class SyntheticBundle
{
    /// <summary>The source of a bundle of at least <paramref name="targetCharacters"/> characters.
    /// The same size gives the same text. Running it sets <c>globalThis.__bundleReady</c> to the
    /// number of modules.</summary>
    public static string Build(int targetCharacters)
    {
        var sb = new StringBuilder(targetCharacters + 8192);
        sb.Append("(()=>{\"use strict\";var __modules={\n");
        var count = 0;
        while (sb.Length < targetCharacters)
        {
            AppendModule(sb, count);
            count++;
        }

        sb.Append("};var __cache={};\n");
        sb.Append("function __require(id){var c=__cache[id];if(c!==undefined){return c.exports;}");
        sb.Append("var m=__cache[id]={exports:{}};__modules[id](m,m.exports,__require);return m.exports;}\n");
        sb.Append(CultureInfo.InvariantCulture, $"for(var i=0;i<{count};i++){{__require(i);}}\n");
        sb.Append(CultureInfo.InvariantCulture, $"globalThis.__bundleReady={count};\n}})();\n");
        return sb.ToString();
    }

    private static void AppendModule(StringBuilder sb, int id)
    {
        var dep = id == 0 ? 0 : id / 2;
        sb.Append(CultureInfo.InvariantCulture, $"{id}:(module,exports,require)=>{{\n");
        sb.Append(CultureInfo.InvariantCulture, $"var dep{id}=require({dep});\n");
        sb.Append(CultureInfo.InvariantCulture, $"const LABEL_{id}=\"module-{id}:\"+typeof dep{id};\n");
        var helpers = id % 8 == 7 ? 48 : 6;
        for (var f = 0; f < helpers; f++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"function helper{id}_{f}(a,b,c){{");
            sb.Append("var out=[];for(let i=0;i<a.length;i++){const v=a[i];");
            sb.Append("if(v==null){continue;}if(typeof v===\"object\"){out.push(Object.keys(v).length+b);}");
            sb.Append("else if(typeof v===\"string\"){out.push(v.split(\",\").map(function(s){return s.trim()+c;}).join(\";\"));}");
            sb.Append("else{out.push(v*b+c);}}");
            sb.Append(CultureInfo.InvariantCulture, $"return {{label:LABEL_{id},items:out,total:out.reduce((x,y)=>x+(+y||0),0)}};}}\n");
        }

        sb.Append(CultureInfo.InvariantCulture, $"class Widget{id}{{constructor(opts){{this.opts=Object.assign({{size:{id % 17},name:\"w{id}\"}},opts);this.state=new Map();}}\n");
        sb.Append("get size(){return this.opts.size;}\n");
        sb.Append("update(key,value){const prev=this.state.get(key);this.state.set(key,value);");
        sb.Append("if(prev!==value){this.emit(\"change\",{key:key,prev:prev,value:value});}return this;}\n");
        sb.Append("emit(type,detail){const list=(this.listeners||{})[type]||[];for(const fn of list){try{fn.call(this,detail);}catch(e){console.error(e);}}}\n");
        sb.Append("on(type,fn){(this.listeners||(this.listeners={}))[type]=((this.listeners||{})[type]||[]).concat([fn]);return ()=>this.off(type,fn);}\n");
        sb.Append("off(type,fn){const list=(this.listeners||{})[type];if(list){this.listeners[type]=list.filter(f=>f!==fn);}}\n");
        sb.Append("async load(url){const r=await fetch(url);if(!r.ok){throw new Error(\"HTTP \"+r.status);}return r.json();}}\n");
        sb.Append(CultureInfo.InvariantCulture, $"var handlers{id}={{\n");
        for (var h = 0; h < 8; h++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"on{h}(event){{const t=event&&event.target;if(!t){{return false;}}return helper{id}_{h % 6}([t.value,t.id,{h}],{h + 1},\"{h}\");}},\n");
        }

        sb.Append("};\n");
        sb.Append(CultureInfo.InvariantCulture, $"var table{id}=[];for(var k=0;k<4;k++){{table{id}.push({{k:k,label:LABEL_{id}+k}});}}\n");
        sb.Append(CultureInfo.InvariantCulture, $"exports.Widget=Widget{id};exports.handlers=handlers{id};exports.table=table{id};exports.helper=helper{id}_0;\n");
        sb.Append("},\n");
    }
}
