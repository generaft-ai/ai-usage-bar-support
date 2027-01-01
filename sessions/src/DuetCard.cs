using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace UsageSessions
{
    // The page and the host use the same small grammar. Neither the surrounding
    // settings text nor a page-supplied object is passed through to the host.
    internal static class DuetCard
    {
        const string Dollars=@"(?:0|[1-9][0-9]{0,8}|[1-9][0-9]{0,2}(?:,[0-9]{3}){1,2})(?:\.[0-9]{1,2})?";
        const string Amount=@"\$\s*("+Dollars+@")\s*(?:\/|of)\s*\$\s*("+Dollars+@")\s*(?:USD\s*)?(?:使用済み|used|spent)";
        const string Weekdays="日月火水木金土";
        const string JapaneseDay=@"[（(]([日月火水木金土])(?:曜日|曜)?[）)]";
        const string JapaneseDate=@"(?:([0-9]{4})年)?([0-9]{1,2})月([0-9]{1,2})日";
        const string JapaneseTime=@"([0-9]{1,2})[:：]([0-9]{2})";
        const string Japanese=JapaneseTime+JapaneseDay+@"にリセット";
        const string DailyJapanese=JapaneseTime+@"にリセットされます";
        const string DatedJapanese=JapaneseDate+"(?:"+JapaneseDay+")?"+JapaneseTime+@"にリセット";
        const string EnglishDay=@"(Sun(?:day)?|Mon(?:day)?|Tue(?:sday)?|Wed(?:nesday)?|Thu(?:rsday)?|Fri(?:day)?|Sat(?:urday)?)";
        const string EnglishTime=@"([0-9]{1,2})(?::([0-9]{2}))?(am|pm)?";
        const string English=@"Resets(?:on)?"+EnglishDay+@",?(?:at)?"+EnglishTime;
        const string TimeFirst=@"Resets(?:at)?"+EnglishTime+@"(?:on"+EnglishDay+@"|\("+EnglishDay+@"\))";
        const string DatedEnglish=@"Resets(?:on)?(Jan(?:uary)?|Feb(?:ruary)?|Mar(?:ch)?|Apr(?:il)?|May|Jun(?:e)?|Jul(?:y)?|Aug(?:ust)?|Sep(?:tember)?|Oct(?:ober)?|Nov(?:ember)?|Dec(?:ember)?)([0-9]{1,2})(?:,([0-9]{4}))?(?:,|,?at)"+EnglishTime;
        const string JsonString=@"""(?:[^""\\\x00-\x1F]|\\(?:/|u[0-9A-Fa-f]{4}))*""";
        const string Pair=JsonString+@"\s*,\s*"+JsonString;
        const string Envelope=@"\A\s*\{\s*(?:""duet""\s*:\s*\[\s*"+Pair+@"\s*,\s*"+Pair+
            @"|""weeklyDuet""\s*:\s*\[\s*"+Pair+@")\s*\]\s*\}\s*\z";
        const RegexOptions Options=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;

        // Exactly one rendered, labelled card in the top-level settings page.
        // A label can be split over inline spans or supplied by the group itself.
        internal static readonly string Script=@"(() => {
  'use strict';
  try {
    if (window.top !== window || !['https://claude.ai/settings/usage', 'https://claude.ai/settings/usage?',
      'https://claude.ai/settings/usage/', 'https://claude.ai/new#settings/usage'].includes(location.href)) return null;
    if (document.querySelector('input[type=password],form[action*=login i],[data-testid=login-form]')) return null;
    const name = /^(?:Claude\s*)?Duet\s*(?:クレジット|credits)$/i;
    const day = /24\s*(?:時間の上限|[-‐‑–]?\s*hour\s*limit)/i;
    const start = /^("+Amount+@")/i, end = /("+Amount+@")$/i;
    const reset = /^(?:"+Japanese+"|"+DatedJapanese+"|"+English+"|"+TimeFirst+"|"+DatedEnglish+@")$/i;
    const dailyClock = /^"+DailyJapanese+@"$/;
    const visible = el => el && !el.closest('[hidden],[aria-hidden=true],[inert],form,[contenteditable=true]') &&
      el.getClientRects().length && (!el.checkVisibility || el.checkVisibility({checkOpacity:true,checkVisibilityCSS:true}));
    const text = el => (el.innerText || '').trim().replace(/\s+/g,' ');
    const named = el => name.test((el.getAttribute('aria-label') || '').trim());
    const meters = el => Array.from(el.querySelectorAll('[role=progressbar],progress')).filter(visible);
    function row(s, bar, daily = false) {
      const a = start.exec(s), b = end.exec(s);
      if (!!a === !!b) return null;
      const m = a || b, r = (a ? s.slice(a[0].length) : s.slice(0,b.index)).replace(/\s/g,'');
      if (!reset.test(r) && !(daily && dailyClock.test(r))) return null;
      if (bar && bar.hasAttribute('aria-valuenow')) {
        const n = bar.getAttribute('aria-valuenow');
        if (!/^[0-9]{1,3}(?:\.[0-9]+)?$/.test(n) || +n > 100 ||
            +(bar.getAttribute('aria-valuemin') || 0) !== 0 || +(bar.getAttribute('aria-valuemax') || 100) !== 100) return null;
        const amount = x => Number(x.replace(/,/g,''));
        if (Math.abs(amount(m[2]) * 100 / amount(m[3]) - Number(n)) > 0.51) return null;
      }
      return [r,m[1]];
    }
    // Some versions put the two rows in separate groups. Only accept the two
    // adjacent children of a single card, never search the page for a daily row.
    function sibling(el,next,w,barCount) {
      const parent = el.parentElement;
      if (!parent || parent===document.body || parent===document.documentElement ||
          !visible(parent) || parent.children.length!==2 || parent.children[0]!==el || parent.children[1]!==next ||
          parent.querySelector('[aria-busy=true]') || text(parent).length>460 ||
          Array.from(parent.childNodes).some(n => n.nodeType===3 && n.nodeValue.trim())) return null;
      const caption = (next.getAttribute('aria-label') || '').trim(), s = text(next);
      const a = day.exec(caption), b = day.exec(s);
      if ((caption && (!a || a[0]!==caption)) || (!a && !b) || (b && b.index!==0)) return null;
      const bars = meters(next);
      if (bars.length!==barCount) return null;
      const d = row(b ? s.slice(b[0].length).trim() : s,bars[0],true);
      return d ? {duet:w.concat(d)} : null;
    }
    function card(el, label) {
      if (!visible(el) || el.closest('[aria-busy=true]')) return null;
      let s = text(el);
      if (!s || s.length > 460) return null;
      // The official title may end in a separate icon-font info button.
      // Strip that glyph only here, never inside an amount or a reset time.
      const title = /^(?:Claude\s*)?Duet\s*(?:クレジット|credits)\s*(?:\uF003\s*)?/i;
      if (!title.test(s) && !label) return null;
      const parts = s.replace(title,'').split(day);
      if (parts.length > 2) return null;
      const bars = meters(el);
      if (bars.length && bars.length !== parts.length) return null;
      const w = row(parts[0].trim(),bars[0]);
      if (!w) return null;
      if (parts.length === 1) {
        // Only a complete, bounded group can report weekly credits alone. Never
        // downgrade a loading or truncated daily row to a weekly-only sample.
        if (!label && !el.matches('[role=group],fieldset,section')) return null;
        if (el.querySelector('[aria-busy=true]') ||
            Array.from(el.querySelectorAll('[aria-label]')).some(x => day.test(x.getAttribute('aria-label')))) return null;
        const next = el.nextElementSibling, parent = el.parentElement;
        const daily = x => visible(x) && (day.test(text(x)) || day.test(x.getAttribute('aria-label') || ''));
        if (daily(next)) return sibling(el,next,w,bars.length);
        if (parent && parent!==document.body && parent!==document.documentElement &&
            Array.from(parent.children).some(x => x!==el && daily(x))) return null;
        return {weeklyDuet:w};
      }
      const d = row(parts[1].trim(),bars[1],true);
      return d ? {duet:w.concat(d)} : null;
    }
    const groups = Array.from(document.querySelectorAll('[role=group],fieldset,section')).filter(el => named(el) && visible(el));
    if (groups.length) return groups.length === 1 ? card(groups[0],true) : null;
    // Some layouts use a visible heading in place of an accessible group.
    const roots = new Set();
    for (const el of document.querySelectorAll('h1,h2,h3,h4,h5,h6,[role=heading],summary,legend,button,strong,span,p,div')) {
      if (!Array.from(el.childNodes).some(n => n.nodeType === 3 && /Duet/i.test(n.nodeValue))) continue;
      if (!visible(el)) continue;
      let root = el;
      for (let i=0; i<8 && root && root!==document.body && root!==document.documentElement; ++i,root=root.parentElement) {
        const s = text(root);
        if (s.length > 460) break;
        if ((day.test(s) && (s.match(/\$/g) || []).length >= 4) ||
            (root.matches('[role=group],fieldset,section') && s.includes('$'))) { roots.add(root); break; }
      }
      if (roots.size > 1) return null;
    }
    return roots.size === 1 ? card(roots.values().next().value,false) : null;
  } catch (_) { return null; }
})()";

        static Match Full(string pattern,string value){
            return Regex.Match(value,@"\A(?:"+pattern+@")\z",Options);
        }
        static int Number(Group g){return g.Success?int.Parse(g.Value,Inv):0;}
        static int Weekday(string value){
            for(int i=0;i<7;i++)if(value.StartsWith(Inv.DateTimeFormat.AbbreviatedDayNames[i],StringComparison.OrdinalIgnoreCase))return i;
            return -1;
        }
        static bool Reset(string value,DateTime now,bool daily,out string label){
            label=null;
            bool clockOnly=false;
            int day=-1,month=0,date=0,year=0,clock;
            Match m;
            if((m=Full(Japanese,value)).Success){
                day=Weekdays.IndexOf(m.Groups[3].Value,StringComparison.Ordinal);clock=1;
            }else if(daily && (m=Full(DailyJapanese,value)).Success){
                clockOnly=true;clock=1;
            }else if((m=Full(DatedJapanese,value)).Success){
                year=Number(m.Groups[1]);month=Number(m.Groups[2]);date=Number(m.Groups[3]);clock=5;
                if(month==0 || date==0 || (m.Groups[1].Success && year==0))return false;
                if(m.Groups[4].Success)day=Weekdays.IndexOf(m.Groups[4].Value,StringComparison.Ordinal);
            }else if((m=Full(English,value)).Success){
                day=Weekday(m.Groups[1].Value);clock=2;
            }else if((m=Full(TimeFirst,value)).Success){
                day=Weekday(m.Groups[4].Value+m.Groups[5].Value);clock=1;
            }else if((m=Full(DatedEnglish,value)).Success){
                for(int i=1;i<=12;i++)if(m.Groups[1].Value.StartsWith(Inv.DateTimeFormat.GetAbbreviatedMonthName(i),StringComparison.OrdinalIgnoreCase))month=i;
                date=Number(m.Groups[2]);year=Number(m.Groups[3]);clock=4;
                if(month==0 || date==0 || (m.Groups[3].Success && year==0))return false;
            }else return false;
            int h=Number(m.Groups[clock]),min=Number(m.Groups[clock+1]);
            string meridian=m.Groups[clock+2].Value.ToLowerInvariant();
            if(meridian=="am" || meridian=="pm"){
                if(h<1 || h>12)return false;
                h=h%12+(meridian=="pm"?12:0);
            }else if(!m.Groups[clock+1].Success)return false;
            if(h>23 || min>59)return false;
            DateTime exact=DateTime.MinValue;
            if(clockOnly){
                // Only the labelled 24-hour row can omit the date. Reject a
                // nonexistent or ambiguous local clock at a DST transition.
                var local=now.ToLocalTime();
                exact=new DateTime(local.Year,local.Month,local.Day,h,min,0,DateTimeKind.Unspecified);
                if(exact<=local)exact=exact.AddDays(1);
                if(TimeZoneInfo.Local.IsInvalidTime(exact) || TimeZoneInfo.Local.IsAmbiguousTime(exact))return false;
                var delta=exact.ToUniversalTime()-now.ToUniversalTime();
                if(delta<=TimeSpan.Zero || delta>TimeSpan.FromHours(24))return false;
                day=(int)exact.DayOfWeek;
            }else if(month!=0 || date!=0 || year!=0){
                var local=now.ToLocalTime();
                if(year==0)year=local.Year+(month<local.Month?1:0);
                exact=new DateTime(year,month,date,h,min,0,DateTimeKind.Local);
                if(day>=0 && day!=(int)exact.DayOfWeek)return false;
                day=(int)exact.DayOfWeek;
            }
            if(day<0)return false;
            label=Weekdays[day]+"曜 "+h.ToString(Inv)+":"+min.ToString("00",Inv);
            return exact==DateTime.MinValue || DuetHistory.ResetAt(label,now)==exact.ToUniversalTime();
        }
        static bool Row(string reset,string amount,DateTime now,bool daily,out string label,out decimal used,out decimal limit){
            used=limit=0;label=null;
            if(String.IsNullOrEmpty(amount) || amount.Length>90 || String.IsNullOrEmpty(reset) || reset.Length>65)return false;
            var m=Full(Amount,amount);
            if(!m.Success || !Reset(reset,now,daily,out label))return false;
            used=decimal.Parse(m.Groups[1].Value,Inv);limit=decimal.Parse(m.Groups[2].Value,Inv);
            return true;
        }
        internal static DuetCredits Parse(string json,DateTime now){
            if(String.IsNullOrEmpty(json) || json.Length>1024 || !Regex.IsMatch(json,Envelope))return null;
            try{
                var data=new JavaScriptSerializer{MaxJsonLength=1024,RecursionLimit=4}.Deserialize<Dictionary<string,string[]>>(json);
                string[] values;
                bool weekly=data.TryGetValue("weeklyDuet",out values);
                if(!weekly)values=data["duet"];
                if(values==null || values.Length!=(weekly?2:4))return null;
                var d=new DuetCredits{Seen=now,WebProfile=true,DayReset=""};
                return Row(values[0],values[1],now,false,out d.Reset,out d.Used,out d.Limit) &&
                    (weekly || Row(values[2],values[3],now,true,out d.DayReset,out d.DayUsed,out d.DayLimit)) &&
                    DuetHistory.Available(d,now)?d:null;
            }catch(ArgumentException){return null;}
            catch(InvalidOperationException){return null;}
            catch(FormatException){return null;}
            catch(OverflowException){return null;}
        }
    }
}
