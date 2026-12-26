using System.Text.RegularExpressions;

namespace StudioHub;

internal static class ArabicTerminology
{
    // Match the longest industrial term first. Never treat a bare W as a width or a bare ash as timber.
    private static readonly Dictionary<string,string> Glossary = new(StringComparer.OrdinalIgnoreCase)
    {
        ["footprint & configuration"]="مساحة الجناح وتكوينه",
        ["ground footprint"]="المساحة الأرضية للجناح",
        ["island plot footprint"]="مساحة قطعة العرض المستقلة",
        ["4-sided open island"]="جناح جزيرة مفتوح من أربع جهات",
        ["arena component specification venue & engineering code"]="عنصر الساحة | المواصفات | اشتراطات الموقع والكود الهندسي",
        ["tiered spectator bleachers"]="مدرجات الجمهور",
        ["east & west tiered spectator bleachers"]="مدرجات الجمهور الشرقية والغربية",
        ["east and west sides"]="الجانبين الشرقي والغربي",
        ["central 5v5 tournament ring"]="ساحة البطولة المركزية بنظام 5v5",
        ["circular dais"]="منصة دائرية",
        ["rear safety rails"]="حواجز حماية خلفية",
        ["live load"]="حمل حي",
        ["truss grid"]="شبكة جمالونات",
        ["tinted producer window"]="نافذة بزجاج مظلل لمخرج البث",
        ["seating three casters"]="يتسع لثلاثة معلّقين",
        ["line-array speakers"]="مكبرات صوت مصفوفة خطيًا",
        ["dual-redundant"]="بازدواجية احتياطية",
        ["arena dimensions & rigging envelope"]="أبعاد الساحة وحدود تعليق التجهيزات",
        ["live shoutcaster & broadcast desk"]="مكتب التعليق المباشر والبث",
        ["backstage AV control & server room"]="غرفة التحكم بالصوت والصورة والخوادم خلف الكواليس",
        ["overhead rigging & baffles"]="أنظمة التعليق العلوية والحواجز الصوتية",
        ["acoustic fins"]="شرائح صوتية",
        ["tally lights"]="مصابيح بيان البث",
        ["broadcast boom arms"]="أذرع تعليق ميكروفونات البث",
        ["four-sided open island pavilion"]="جناح جزيرة مفتوح من أربع جهات",
        ["island plot"]="قطعة عرض مستقلة",
        ["symmetrical fiber drops"]="وصلات ألياف ضوئية متماثلة السرعة في الاتجاهين",
        ["solid ash drafting table"]="طاولة رسم من خشب الدردار المصمت",
        ["two lounge chairs"]="مقعدان للاسترخاء",
        ["raw birch plywood"]="خشب رقائقي من البتولا الخام",
        ["low-voltage LED ceiling drivers"]="وحدات تشغيل إضاءة السقف LED منخفضة الجهد",
        ["plinth toe-kick strips"]="شرائط إضاءة غائرة أسفل قواعد العرض",
        ["LED toe-kick"]="إضاءة LED غائرة أسفل القاعدة",
        ["VR pods"]="وحدات تجربة الواقع الافتراضي",
        ["3-tier curved risers"]="مدرجات منحنية من ثلاثة مستويات",
        ["central arena plot"]="مساحة الساحة المركزية",
        ["enclosed booth"]="كابينة مغلقة",
        ["perimeter safety rail"]="حاجز أمان محيطي",
        ["seamless matte light-grey vinyl flooring"]="أرضية فينيل متصلة بلا فواصل بلون رمادي فاتح مطفي",
        ["enclosed sound-insulated north technical core"]="غرفة تقنية مغلقة ومعزولة صوتيًا في الجهة الشمالية",
        ["housing the video switcher"]="تضم جهاز تبديل مصادر الفيديو",
        ["tournament game servers"]="خوادم ألعاب البطولة",
        ["rack-mounted UPS units"]="وحدات طاقة غير منقطعة (UPS) مثبتة في حوامل",
        ["active HVAC cooling exhaust"]="نظام طرد هواء نشط لوحدات التكييف والتهوية",
        ["zero threshold joints"]="فواصل مستوية دون عتبات",
        ["ash dining table"]="طاولة طعام من خشب الدردار",
        ["private specifier meeting alcove"]="ركن اجتماعات خاص بمحددي المواصفات",
        ["quiet semi-enclosed room"]="غرفة هادئة شبه مغلقة",
        ["tucked behind the central timber screen"]="خلف الفاصل الخشبي المركزي",
        ["pendant lighting"]="إضاءة معلّقة",
        ["plot dimensions"]="أبعاد مساحة العرض",
        ["glulam post-and-beam grid"]="شبكة أعمدة وعوارض من الخشب الرقائقي الملصق",
        ["dry mechanical mortise-and-tenon"]="تعشيقات ميكانيكية جافة بنظام النقر واللسان",
        ["concealed steel knife-plate connectors"]="وصلات مخفية بصفائح فولاذية مدسوسة داخل الخشب",
        ["full wheelchair turning radius"]="نصف قطر الدوران الكامل للكرسي المتحرك",
        ["at gallery turns"]="عند منعطفات المعرض",
        ["minimum clear path width"]="الحد الأدنى للعرض الصافي للممر",
        ["no ceiling suspension"]="يُمنع التعليق من السقف",
        ["self-supporting timber frame"]="هيكل خشبي قائم بذاته",
        ["zero-VOC matte hardwax oil"]="زيت شمع صلب مطفي خالٍ من المركبات العضوية المتطايرة",
        ["zero PVC decals, foamboard, or backlit acrylic boxes"]="يُمنع استخدام ملصقات PVC أو ألواح الفوم أو صناديق الأكريليك ذات الإضاءة الخلفية",
        ["three cantilevered plinths"]="ثلاث قواعد عرض كابولية",
        ["on-center"]="بين المحاور",
        ["recycled wool acoustic felt"]="لباد صوتي من الصوف المعاد تدويره",
        ["concealed steel cantilever frame"]="إطار فولاذي كابولي مخفي",
        ["timber joinery"]="وصلات النجارة الخشبية",
        ["architectural element specification fair authority & accessibility"]="العنصر المعماري | المواصفات | اشتراطات المعرض وإتاحة الوصول",
        ["european white ash"]="خشب الدردار الأوروبي الأبيض",
        ["glulam beams"]="عوارض من الخشب الرقائقي الملصق",
        ["vertical ash louvers"]="شرائح رأسية من خشب الدردار",
        ["minimum clear path"]="الحد الأدنى لعرض الممر الصافي",
        ["cantilevered display plinths"]="قواعد عرض كابولية",
        ["luminous coffered ceiling"]="سقف مضيء بتجويفات هندسية",
        ["raw sanded Baltic birch plywood"]="خشب رقائقي من البتولا البلطيقية الخام المصنفرة",
        ["honed limestone floor pavers"]="بلاطات أرضية من الحجر الجيري المصقول بلمسة مطفية",
        ["4-sided open island stand"]="جناح جزيرة مفتوح من أربع جهات",
        ["1-sided open inline double-decker"]="جناح صفّي من طابقين مفتوح من جهة واحدة",
        ["inline double-decker exhibition stand"]="جناح عرض صفّي من طابقين",
        ["parameter specification venue constraint / rule"]="البند | المواصفات | اشتراطات موقع المعرض",
        ["structural element specification venue & safety code"]="العنصر الإنشائي | المواصفات | اشتراطات موقع المعرض والسلامة",
        ["three freestanding angled touch-screen pedestals"]="ثلاث قواعد عرض مستقلة ومائلة لشاشات اللمس",
        ["vertical acoustic timber louvers"]="شرائح خشبية رأسية للمعالجة الصوتية",
        ["zero-threshold transitions"]="انتقالات مستوية من دون عتبات",
        ["concealed Cat6 and power routing"]="تمديدات مخفية لكابلات Cat6 والطاقة",
        ["interactive software kiosks"]="أكشاك تفاعلية لعرض البرمجيات",
        ["dual Schuko outlets"]="مقابس شوكو مزدوجة",
        ["two-story structural mezzanine"]="هيكل إنشائي من طابقين يتضمن ميزانين",
        ["upper mezzanine deck"]="أرضية الميزانين العلوي",
        ["live floor load rating"]="قدرة تحمّل الأرضية للأحمال الحية",
        ["vehicle articulation ramp"]="منحدر لعرض حركة نظام تعليق المركبة",
        ["reinforced steel rock-crawl frame"]="إطار فولاذي معزّز لمحاكاة اجتياز الصخور",
        ["deck floor at"]="منسوب أرضية الميزانين",
        ["max overall stand height"]="أقصى ارتفاع إجمالي للجناح",
        ["interactive climbing wall"]="جدار تسلق تفاعلي",
        ["laminated glass and steel cable balustrade"]="حاجز حماية من الزجاج المصفّح والكابلات الفولاذية",
        ["straight-run staircase"]="درج مستقيم بمسار واحد",
        ["textured sandstone climbing panels"]="ألواح تسلق بنسيج الحجر الرملي",
        ["dual auto-belay anchors"]="نقطتا تثبيت لنظام التأمين التلقائي للمتسلقين",
        ["four saddle stools"]="أربعة مقاعد على شكل سرج",
        ["climbing harnesses"]="أحزمة أمان للتسلق",
        ["impact-attenuating crash pad"]="وسادة حماية ممتصة للصدمات",
        ["dual continuous handrails"]="درابزين مستمر على الجانبين",
        ["non-slip nosings"]="حواف درجات مانعة للانزلاق",
        ["concealed greywater waste tanks"]="خزانات المياه الرمادية المخفية",
        ["specification item dimension / detail venue regulation"]="بند المواصفات | الأبعاد والتفاصيل | اشتراطات موقع المعرض",
        ["venue regulation"]="اشتراطات موقع المعرض",
        ["for grinders"]="للمطاحن",
        ["for grinders, fridge, lighting, and POS"]="للمطاحن والثلاجة والإضاءة ونظام نقاط البيع",
        ["for espresso boiler"]="لغلاية الإسبريسو",
        ["electrical load"]="الحمل الكهربائي:",
        ["warm hospitality glow across pendants and shelf grazing strips"]="إضاءة دافئة وترحيبية من المصابيح المعلّقة وشرائط إضاءة موجّهة بمحاذاة الرفوف",
        ["track spotlights mounted inside the pergola frame"]="كشافات على مسار مثبّت داخل إطار البرجولة",
        ["from both approaching aisle angles"]="من زاويتي الممرين المؤديين إلى الجناح",
        ["barista station"]="محطة الباريستا",
        ["the barista station"]="محطة الباريستا",
        ["is to the left of"]="على يسار",
        ["is to the right of"]="على يمين",
        ["the bistro seating area"]="منطقة جلوس البيسترو",
        ["render depicts"]="يُظهر المنظور",
        ["timber pergola structure"]="هيكل برجولة خشبية",
        ["with hanging greenery"]="مع نباتات متدلية",
        ["over a terrazzo bar"]="فوق بار من التيرازو",
        ["seating area"]="منطقة الجلوس",
        ["confirm the footprint"]="تأكيد مساحة الجناح",
        ["or mark it as not applicable"]="أو تحديد أن البند لا ينطبق",
        ["biophilic styling"]="تصميم مستوحى من الطبيعة:",
        ["timber finishes"]="تشطيبات الأخشاب",
        ["food-safe surfaces"]="أسطح آمنة لملامسة الطعام",
        ["compliant with municipal health code regulations"]="المطابقة للاشتراطات الصحية للبلدية",
        ["furnished with"]="من ضمن التجهيزات:",
        ["what is the specific brand name of the"]="ما العلامة التجارية المحددة لـ",
        ["are there any specific color codes or material samples available for the"]="هل تتوفر أكواد ألوان محددة أو عينات خامات لـ",
        ["the international specialty coffee & hospitality expo"]="المعرض الدولي للقهوة المتخصصة والضيافة",
        ["for relaxed buyer meetings"]="لاجتماعات المشترين المريحة",
        ["confirm the required deliverables"]="تأكيد المخرجات المطلوبة",
        ["2-sided open corner stand"]="جناح زاوية مفتوح من جانبين",
        ["two-sided corner booth"]="جناح زاوية مفتوح من جانبين",
        ["shelf grazing strips"]="شرائط إضاءة موجّهة بمحاذاة الرفوف",
        ["lighting temperature"]="درجة حرارة لون الإضاءة:",
        ["spare cups"]="أكواب احتياطية",
        ["staff personal belongings"]="المتعلقات الشخصية للعاملين",
        ["detailed material sample board"]="لوحة تفصيلية لعينات الخامات",
        ["visual presentation"]="العرض البصري",
        ["anchors the open corner diagonal"]="يشكّل نقطة ارتكاز على قطر الركن المفتوح",
        ["back-of-house pantry & dry storage"]="غرفة مؤن خلفية ومخزن جاف",
        ["fresh/greywater jerrycans"]="عبوات للمياه العذبة والمياه الرمادية",
        ["artisan espresso & pour-over bar"]="بار الإسبريسو والقهوة المقطرة يدويًا",
        ["bistro wholesale consultation nook"]="ركن جلسات البيسترو لمشاورات البيع بالجملة",
        ["warm limewash plaster finish"]="تشطيب لياسة بدهان جيري دافئ اللون",
        ["warm sand limewash plaster walls"]="جدران مكسوة باللياسة ودهان جيري بلون رملي دافئ",
        ["single-phase"]="أحادي الطور",
        ["booth dimensions & venue parameters"]="أبعاد الجناح واشتراطات موقع المعرض",
        ["footprint & type"]="المساحة ونوع الجناح",
        ["photorealistic day/show-floor perspective renders"]="مناظير واقعية نهارية للجناح في صالة العرض",
        ["pergola beams"]="عوارض البرجولة",
        ["overhead timber pergola slats"]="شرائح البرجولة الخشبية العلوية",
        ["timber pergola height"]="ارتفاع البرجولة الخشبية",
        ["no ceiling rigging permitted"]="يُمنع التعليق من السقف",
        ["low-bay hall"]="قاعة منخفضة السقف",
        ["tasting bar counter"]="كاونتر التذوق",
        ["retail packaging & story wall"]="عبوات البيع بالتجزئة وجدار قصة العلامة التجارية",
        ["floating natural ash shelves"]="رفوف عائمة من خشب الدردار الطبيعي",
        ["concealed warm LED underside strips"]="شرائط إضاءة LED دافئة مخفية أسفل الرفوف",
        ["under-counter refrigerator"]="ثلاجة أسفل سطح العمل",
        ["under-counter water filtration/pump system"]="نظام ترشيح وضخ المياه أسفل سطح العمل",
        ["exact cut-outs"]="فتحات بالمقاسات الدقيقة",
        ["raw natural ash wood"]="خشب الدردار الطبيعي الخام (Ash)",
        ["natural ash timber"]="خشب الدردار الطبيعي (Ash)",
        ["ash wood"]="خشب الدردار (Ash)",
        ["natural ash shelves"]="رفوف من خشب الدردار الطبيعي",
        ["oak-effect"]="بمظهر خشب البلوط",
        ["oak-effect plank floor"]="أرضية ألواح بمظهر خشب البلوط",
        ["sage green"]="الأخضر المريمي",
        ["sage green matte cabinetry"]="خزائن باللون الأخضر المريمي المطفي",
        ["fluted terracotta"]="تيراكوتا مخددة",
        ["fluted terracotta ceramic tiles"]="بلاط سيراميك من التيراكوتا المخددة",
        ["fluted terracotta bar cladding"]="كسوة البار من التيراكوتا المخددة",
        ["honed"]="مصقول بلمسة مطفية",
        ["honed terrazzo"]="تيرازو مصقول بلمسة مطفية",
        ["honed white-and-ochre terrazzo countertop"]="سطح عمل من التيرازو الأبيض والأصفر الترابي المصقول بلمسة مطفية",
        ["terrazzo countertops"]="أسطح عمل من التيرازو",
        ["honed terrazzo countertops"]="أسطح عمل من التيرازو المصقول بلمسة مطفية",
        ["slatted timber pocket door"]="باب خشبي بشرائح ينزلق داخل تجويف الجدار",
        ["upholstered seating"]="مقاعد منجدة",
        ["fern planters"]="أحواض نبات السرخس",
        ["trailing pothos"]="نبات البوتس المتدلي",
        ["fire-rated preserved eucalyptus"]="أوراق أوكالبتوس محفوظة ومصنفة لمقاومة الحريق",
        ["spun-brass"]="نحاس أصفر مشكّل بالدوران",
        ["spun-brass dome pendant lights"]="مصابيح معلقة بقباب من النحاس الأصفر المشكّل بالدوران",
        ["backlit brass-lettered origin map"]="خريطة مناطق المنشأ بحروف من النحاس الأصفر وإضاءة خلفية",
        ["drainage grommets"]="حلقات حماية فتحات مرور أنابيب الصرف",
        ["bar millwork drawings"]="الرسومات التنفيذية لأعمال نجارة البار",
        ["joinery shop drawings"]="رسومات تنفيذية لوصلات النجارة",
        ["ventilation grilles"]="شبكات تهوية",
        ["under-counter refrigeration"]="وحدات التبريد أسفل سطح العمل",
        ["water tank access"]="إمكانية الوصول إلى خزان المياه",
        ["for accessibility"]="لتيسير الاستخدام للأشخاص ذوي الإعاقة",
        ["accessibility"]="إمكانية الوصول للأشخاص ذوي الإعاقة",
        ["pitcher rinser"]="جهاز شطف أباريق الحليب",
        ["built-in pitcher rinser"]="جهاز مدمج لشطف أباريق الحليب",
        ["espresso machine"]="ماكينة إسبريسو",
        ["precision grinders"]="مطاحن قهوة دقيقة",
        ["oat milk"]="حليب الشوفان",
        ["dry bean stock"]="مخزون حبوب البن الجافة",
        ["coffee bag"]="كيس قهوة",
        ["coffee bags"]="أكياس قهوة",
        ["coffee bag displays"]="عرض أكياس القهوة",
        ["food-preparation counters"]="أسطح تحضير الطعام",
        ["greywater waste tanks"]="خزانات المياه الرمادية",
        ["north"]="الشمال", ["east"]="الشرق", ["south"]="الجنوب", ["west"]="الغرب",
        ["north-east"]="الشمال الشرقي", ["north-west"]="الشمال الغربي",
        ["south-east"]="الجنوب الشرقي", ["south-west"]="الجنوب الغربي",
        ["north & east aisles open"]="الممران الشمالي والشرقي مفتوحان",
        ["south & west back walls"]="الجدارين الخلفيين الجنوبي والغربي",
        ["north and east boundaries"]="الحدين الشمالي والشرقي",
        ["east corner"]="الركن الشرقي", ["west rear wall"]="الجدار الخلفي الغربي",
        ["beveled brass edge trim"]="حلية حواف مشطوفة من النحاس الأصفر",
        ["two precision grinders"]="مطحنتان دقيقتان للقهوة",
        ["four woven-cane wooden chairs"]="أربعة كراسٍ خشبية بخيزران مجدول",
        ["three spun-brass dome pendant lights"]="ثلاثة مصابيح معلقة بقباب من النحاس الأصفر المشكّل بالدوران",
    };

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex Phrases = new(
        @"(?<![\p{L}\d])(?:" + string.Join("|",Glossary.Keys.OrderByDescending(k=>k.Length).Select(Regex.Escape)) +
        @")(?![\p{L}\d])", Options);

    private static readonly Regex Axis = new(@"(?<!\d)(?<value>\d+(?:[.,]\d+)*\s*(?:mm|cm|m))\s+(?<axis>[WHDL])\b");
    private static readonly Regex Furniture = new(
        @"\b(?<count>one|two|three|four|\d+)\s+(?<size>\d+(?:[.,]\d+)*\s*(?:mm|cm|m))\s+round\s+(?<top>terrazzo-top\s+)?(?:bistro\s+)?tables?\b",Options);

    // The PDF reader can wrap a single table cell or a requirement across multiple physical lines.
    internal static string Reflow(string source) =>
        Regex.Replace(Regex.Replace(source,@"(?<=\p{L})-\r?\n(?=[a-z])","-"),@"(?<=[\p{L}\d,×])\r?\n(?=& |[a-z]|[NWSE]\b|\d+ mm H\b)"," ");

    internal static string Prepare(string text)
    {
        text=Regex.Replace(text,@"\b(\d+\s*A) 3-phase main power drop\b",
            m=>Lock("تغذية كهربائية رئيسية ثلاثية الطور بتيار "+m.Groups[1].Value),Options);
        text=Regex.Replace(text,@"\b(\d+)-seat ash dining table\b",
            m=>Lock("طاولة طعام من خشب الدردار تتسع لعدد "+m.Groups[1].Value+" أشخاص"),Options);
        text=Regex.Replace(text,@"\bconcealed (\d+)-inch CAD presentation monitor\b",
            m=>Lock("شاشة مخفية مقاس "+m.Groups[1].Value+" بوصة لعرض رسومات CAD"),Options);
        text=Regex.Replace(text,@"\b(?:low-profile )?(\d+(?:[.,]\d+)?\s*mm) perimeter safety rail\b",
            m=>Lock("حاجز أمان محيطي"+(m.Value.StartsWith("low-profile",StringComparison.OrdinalIgnoreCase)?" منخفض":"")+" بارتفاع "+m.Groups[1].Value),Options);
        text=Regex.Replace(text,@"\b(\d+)\s+bays\s+@",m=>Lock(m.Groups[1].Value+" وحدات بأبعاد"),Options);
        text=Regex.Replace(text,@"\b(\d+:\d+(?:\.\d+)?)\s+slope\b",m=>Lock("ميل بنسبة "+m.Groups[1].Value),Options);
        text=Regex.Replace(text,@"\b(\d+) seats total\b",m=>Lock("إجمالي المقاعد "+m.Groups[1].Value),Options);
        text=Regex.Replace(text,@"\b(\d+) dual Schuko outlets\b",m=>Lock(m.Groups[1].Value+" مقبس شوكو مزدوجًا"),Options);
        text=Regex.Replace(text,@"\b(\d+)\s+risers @ (\d+ mm) / (\d+ mm) going\b",
            m=>Lock(m.Groups[1].Value+" قائمة بارتفاع "+m.Groups[2].Value+" وعمق النائمة "+m.Groups[3].Value),Options);
        text=Regex.Replace(text,@"\b(\d+(?:[.,]\d+)?\s*mm) thick\b",m=>Lock("بسماكة "+m.Groups[1].Value),Options);
        text=Regex.Replace(text,@"\brequired for Zone (\d+)\b",m=>Lock("المطلوبة للمنطقة "+m.Groups[1].Value),Options);
        text=Regex.Replace(text,@"\bRAL\s+\d{4}\b",m=>Lock(m.Value),Options);
        text=Regex.Replace(text,@"\bsupplemented by discreet (\d+\s*K) track spotlights\b",
            m=>Lock("تُكمّلها كشافات غير بارزة على مسار بدرجة حرارة لون "+m.Groups[1].Value),Options);
        text=Regex.Replace(text,@"\bmounted inside the pergola frame\b",Lock("مثبّت داخل إطار البرجولة"),Options);
        text=Regex.Replace(text,@"\bwith a (\d+(?:[.,]\d+)?\s*m²) two-sided corner booth\b",
            m=>Lock("بجناح زاوية مفتوح من جانبين مساحته "+m.Groups[1].Value),Options);
        text=Regex.Replace(text,@"\bOne (\d+\s*A) single-phase main supply\b",
            m=>Lock("مصدر تغذية رئيسي واحد أحادي الطور بتيار "+m.Groups[1].Value),Options);
        text=Regex.Replace(text,@"\bdedicated (\d+\s*A) breaker\b",
            m=>Lock("قاطع مستقل بتيار "+m.Groups[1].Value),Options);
        text=Regex.Replace(text,@"\b(\d+)\s+cases of oat milk/dairy\b",
            m=>Lock(m.Groups[1].Value+" كرتونة من حليب الشوفان/الألبان"),Options);
        text=Regex.Replace(text,@"\b(\d+(?:[.,]\d+)?\s*L)\s+fresh/greywater jerrycans\b",
            m=>Lock("عبوات (جراكن) بسعة "+m.Groups[1].Value+" للمياه العذبة والمياه الرمادية"),Options);
        text=Regex.Replace(text,@"\bZone\s+(\d+)\s+—",m=>Lock("المنطقة "+m.Groups[1].Value+" —"),Options);
        text=Regex.Replace(text,@"\bAlong the (\d+(?:[.,]\d+)?\s*(?:mm|cm|m)) (north|south|east|west) rear wall\b",
            m=>Lock("على امتداد الجدار الخلفي "+Glossary[m.Groups[2].Value]+"ي بطول "+m.Groups[1].Value),Options);
        text=Regex.Replace(text,@"\bPositioned at the (north|south|east|west) corner end\b",
            m=>Lock("في نهاية الركن "+Glossary[m.Groups[1].Value]+"ي"),Options);
        text=Regex.Replace(text,@"\bTucked into the ((?:north|south)-(?:east|west)) rear corner behind\b",
            m=>Lock("مخفي في الركن الخلفي "+Glossary[m.Groups[1].Value]+" خلف"),Options);
        text=Regex.Replace(text,@"\b(\d+(?:[.,]\d+)?\s*L)\s+under-counter refrigerator\b",
            m=>Lock("ثلاجة أسفل سطح العمل بسعة "+m.Groups[1].Value),Options);
        text=Regex.Replace(text,@"\b(\d+(?:[.,]\d+)?\s*mm)\s+lowered section at (\d+(?:[.,]\d+)?\s*mm)\s+H\b",
            m=>Lock("جزء منخفض بطول "+m.Groups[1].Value+" على ارتفاع "+m.Groups[2].Value),Options);
        text=Regex.Replace(text,@"\b(\d+(?:[.,]\d+)?\s*(?:kg|g)(?:\s*/\s*\d+(?:[.,]\d+)?\s*(?:kg|g))*)\s+coffee bag displays\b",
            m=>Lock("عرض أكياس القهوة بوزن "+m.Groups[1].Value),Options);
        text=Regex.Replace(text,@"\b(\d+)-group commercial espresso machine\b",
            m=>Lock("ماكينة إسبريسو تجارية بعدد "+m.Groups[1].Value+" من مجموعات التحضير"),Options);
        text=Furniture.Replace(text,m=>{
            string count=m.Groups["count"].Value.ToLowerInvariant() switch
            {
                "one"=>"طاولة واحدة مستديرة", "two"=>"طاولتان مستديرتان",
                "three"=>"ثلاث طاولات مستديرة", "four"=>"أربع طاولات مستديرة",
                var n=>"عدد "+n+" من الطاولات المستديرة"
            };
            string top=m.Groups["top"].Success?" بسطح من التيرازو":"";
            return Lock(count+top+"، قطر كل منها "+m.Groups["size"].Value);
        });
        text=Axis.Replace(text,m=>{
            var axis=m.Groups["axis"].Value switch { "W"=>"العرض", "H"=>"الارتفاع", "L"=>"الطول", _=>"العمق" };
            return Lock(axis+" "+m.Groups["value"].Value);
        });
        return Phrases.Replace(text,m=>Lock(Glossary[m.Value]));
    }

    // If the only English left is list syntax, preserve the source structure without inference.
    internal static string RenderList(string prepared)
    {
        if (!prepared.Contains('\uE000')) return prepared;
        return Regex.Replace(prepared,Locked+@"|^Must house\b|^Includes\b|^Stores(?= +\uE000)|\b(?:and|plus)\b|\ban?(?= +\uE000)",m=>
            m.Value.ToLowerInvariant() switch {
                "must house"=>"يجب أن يتسع لما يلي:", "includes"=>"يشمل",
                "stores"=>"تُخزّن فيها", "and" or "plus"=>"و", "a" or "an"=>"", _=>m.Value
            },Options);
    }

    internal static string Polish(string text)
    {
        text=Regex.Replace(text,@"[,;](?=[ \t])",m=>m.Value==","?"،":"؛");
        text=Regex.Replace(text,@"(?<!\p{L})و[ \t]+(?=[ء-ي])","و");
        // Attach generated Arabic prefixes only to Arabic words, never to units, codes or another line.
        text=Regex.Replace(text,@"(?<!\p{L})([وف]?)ل+ـ+[ \t]+خزائن\b","$1للخزائن");
        text=Regex.Replace(text,@"(?<!\p{L})([وف]?)للـ+[ \t]+ماكينة\b","$1لماكينة");
        text=Regex.Replace(text,@"\?$","؟");
        text=Regex.Replace(text,@"(?<!\p{L})([وف]?)للـ+[ \t]+(?:ال)?(?=[ء-ي])","$1لل");
        text=Regex.Replace(text,@"(?<!\p{L})([وف]?)لـ+[ \t]+ال(?=[ء-ي])","$1لل");
        return Regex.Replace(text,@"(?<!\p{L})([وف]?[لبك]|و)ـ+[ \t]+(?=[ء-ي])","$1");
    }

    private static string Lock(string value)=>"\uE000"+value+"\uE001";
    internal const string Locked=@"\uE000[^\uE001]+\uE001";
}

