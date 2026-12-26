using System.Text.Json;
using Xunit;

namespace StudioHub.Tests;

public class ArabicSummaryTests
{
    [Theory]
    [InlineData("Must house a 2-group commercial espresso machine (780 mm W), two precision grinders, a built-in pitcher rinser, under-counter water filtration/pump system, and a 120 L under-counter refrigerator.",
        "يجب أن يتسع لما يلي: ماكينة إسبريسو تجارية بعدد 2 من مجموعات التحضير (العرض 780 mm)، مطحنتان دقيقتان للقهوة، جهاز مدمج لشطف أباريق الحليب، نظام ترشيح وضخ المياه أسفل سطح العمل، وثلاجة أسفل سطح العمل بسعة 120 L.")]
    [InlineData("780 mm W","العرض 780 mm")]
    [InlineData("125A 3-phase main power drop","تغذية كهربائية رئيسية ثلاثية الطور بتيار 125A")]
    [InlineData("seamless matte light-grey vinyl flooring","أرضية فينيل متصلة بلا فواصل بلون رمادي فاتح مطفي")]
    [InlineData("Enclosed sound-insulated north technical core housing the video switcher, tournament game servers, rack-mounted UPS units, and active HVAC cooling exhaust",
        "غرفة تقنية مغلقة ومعزولة صوتيًا في الجهة الشمالية تضم جهاز تبديل مصادر الفيديو، خوادم ألعاب البطولة، وحدات طاقة غير منقطعة (UPS) مثبتة في حوامل، ونظام طرد هواء نشط لوحدات التكييف والتهوية")]
    [InlineData("two lounge chairs","مقعدان للاسترخاء")]
    [InlineData("raw birch plywood","خشب رقائقي من البتولا الخام")]
    [InlineData("4 VR pods","4 وحدات تجربة الواقع الافتراضي")]
    [InlineData("400 mm perimeter safety rail","حاجز أمان محيطي بارتفاع 400 mm")]
    [InlineData("6 bays @ 2,200 mm × 1,800 mm","6 وحدات بأبعاد 2,200 mm × 1,800 mm")]
    [InlineData("1:10\nslope","ميل بنسبة 1:10")]
    [InlineData("1:12 slope","ميل بنسبة 1:12")]
    [InlineData("solid ash drafting table","طاولة رسم من خشب الدردار المصمت")]
    [InlineData("full wheelchair turning radius","نصف قطر الدوران الكامل للكرسي المتحرك")]
    [InlineData("5.0 kN/m² (500 kg/m²)","5.0 kN/m² (500 kg/m²)")]
    [InlineData("10 Gbps","10 Gbps")]
    [InlineData("300 mm thick","بسماكة 300 mm")]
    [InlineData("19 risers @ 163 mm / 260 mm\ngoing","19 قائمة بارتفاع 163 mm وعمق النائمة 260 mm")]
    [InlineData("East & West Tiered Spectator Bleachers","مدرجات الجمهور الشرقية والغربية")]
    [InlineData("three freestanding angled touch-screen pedestals","ثلاث قواعد عرض مستقلة ومائلة لشاشات اللمس")]
    [InlineData("What is the specific brand name of the espresso machine required for Zone 1?","ما العلامة التجارية المحددة لماكينة إسبريسو المطلوبة للمنطقة 1؟")]
    [InlineData("Are there any specific color codes or material samples available for the sage green matte cabinetry (RAL 6021)?","هل تتوفر أكواد ألوان محددة أو عينات خامات للخزائن باللون الأخضر المريمي المطفي (RAL 6021)؟")]
    [InlineData("concealed greywater waste tanks","خزانات المياه الرمادية المخفية")]
    [InlineData("Venue Regulation","اشتراطات موقع المعرض")]
    [InlineData("16A for grinders","16A للمطاحن")]
    [InlineData("from both approaching\r\naisle angles","من زاويتي الممرين المؤديين إلى الجناح")]
    [InlineData("barista station","محطة الباريستا")]
    [InlineData("for relaxed buyer meetings","لاجتماعات المشترين المريحة")]
    [InlineData("Confirm the required deliverables.","تأكيد المخرجات المطلوبة.")]
    [InlineData("40 cases of oat milk/dairy","40 كرتونة من حليب الشوفان/الألبان")]
    [InlineData("25.5 L fresh/greywater jerrycans","عبوات (جراكن) بسعة 25.5 L للمياه العذبة والمياه الرمادية")]
    [InlineData("2-sided open Corner Stand","جناح زاوية مفتوح من جانبين")]
    [InlineData("shelf grazing strips","شرائط إضاءة موجّهة بمحاذاة الرفوف")]
    [InlineData("Electrical Load One 32A single-phase main supply (dedicated 16A breaker for espresso boiler; 16A for grinders, fridge, lighting, and POS).",
        "الحمل الكهربائي: مصدر تغذية رئيسي واحد أحادي الطور بتيار 32A (قاطع مستقل بتيار 16A لغلاية الإسبريسو؛ 16A للمطاحن والثلاجة والإضاءة ونظام نقاط البيع).")]
    [InlineData("The barista station is to the left of the bistro seating area. [S2]","محطة الباريستا على يسار منطقة جلوس البيسترو. [S2]")]
    [InlineData("Confirm the footprint or mark it as not applicable.","تأكيد مساحة الجناح أو تحديد أن البند لا ينطبق.")]
    [InlineData("4,000 mm, 2,400 mm","4,000 mm، 2,400 mm")]
    [InlineData("Overhead timber pergola slats","شرائح البرجولة الخشبية العلوية")]
    [InlineData("Along the 4 m west rear wall.","على امتداد الجدار الخلفي الغربي بطول 4 m.")]
    [InlineData("Positioned at the east corner end.","في نهاية الركن الشرقي.")]
    [InlineData("Tucked into the south-west rear corner behind a slatted timber pocket door.","مخفي في الركن الخلفي الجنوب الغربي خلف باب خشبي بشرائح ينزلق داخل تجويف الجدار.")]
    [InlineData("780 W","780 W")]
    [InlineData("120 L","120 L")]
    [InlineData("950\nmm H","الارتفاع 950 mm")]
    [InlineData("North\r\n& East aisles open","الممران الشمالي والشرقي مفتوحان")]
    [InlineData("250g/1kg coffee bag displays","عرض أكياس القهوة بوزن 250g/1kg")]
    [InlineData("two 650 mm round terrazzo-top bistro tables","طاولتان مستديرتان بسطح من التيرازو، قطر كل منها 650 mm")]
    [InlineData("2 800 mm round tables","عدد 2 من الطاولات المستديرة، قطر كل منها 800 mm")]
    [InlineData("raw natural ash wood","خشب الدردار الطبيعي الخام (Ash)")]
    [InlineData("pitcher rinser","جهاز شطف أباريق الحليب")]
    [InlineData("fluted terracotta","تيراكوتا مخددة")]
    [InlineData("honed","مصقول بلمسة مطفية")]
    [InlineData("sage green","الأخضر المريمي")]
    [InlineData("fern planters","أحواض نبات السرخس")]
    [InlineData("oat milk","حليب الشوفان")]
    [InlineData("dry bean stock","مخزون حبوب البن الجافة")]
    [InlineData("oak-effect","بمظهر خشب البلوط")]
    [InlineData("slatted timber pocket door","باب خشبي بشرائح ينزلق داخل تجويف الجدار")]
    [InlineData("upholstered seating","مقاعد منجدة")]
    [InlineData("backlit brass-lettered origin map","خريطة مناطق المنشأ بحروف من النحاس الأصفر وإضاءة خلفية")]
    [InlineData("for accessibility","لتيسير الاستخدام للأشخاص ذوي الإعاقة")]
    [InlineData("spun-brass","نحاس أصفر مشكّل بالدوران")]
    [InlineData("Bar Millwork Drawings: drainage\ngrommets","الرسومات التنفيذية لأعمال نجارة البار: حلقات حماية فتحات مرور أنابيب الصرف")]
    public async Task TechnicalPhrasesStayIntact(string source,string expected)
    {
        Assert.Equal(expected,await ArabicSummary.TranslateAsync(source,default,(_,_,_,_)=>throw new Exception("Unexpected inference")));
    }

    [Theory]
    [InlineData("لـ وحدات، لـ عرض، للـ ماكينة، للـ خزائن","لوحدات، لعرض، لماكينة، للخزائن")]
    [InlineData("لـ الخزائن وبـ إضاءة","للخزائن وبإضاءة")]
    [InlineData("لـ LED\nلـ 780 mm","لـ LED\nلـ 780 mm")]
    public void ArabicPrefixesRespectWordBoundaries(string text,string expected)
    {
        Assert.Equal(expected,ArabicTerminology.Polish(text));
    }

    [Theory]
    [InlineData("السماكة [[1]] سم")]
    [InlineData("السماكة 300 mm سم")]
    public async Task RejectsExtraUnitEvenWhenTheDigitsMatch(string text)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(()=>ArabicSummary.TranslateAsync(
            "Thickness 300 mm",default,(_,_,_,_)=>Task.FromResult(JsonSerializer.Serialize(new {line1=text}))));
    }

    [Theory]
    [InlineData("جهاز غسل القفازات")]
    [InlineData("جهاز شطف أباريق الحليب جهاز شطف أباريق الحليب")]
    [InlineData("[[1]] [[1]]")]
    public async Task RejectsMissingOrRepeatedEquipment(string answer)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(()=>ArabicSummary.TranslateAsync(
            "Install a pitcher rinser",default,(_,_,_,_)=>Task.FromResult(JsonSerializer.Serialize(new {line1=answer}))));
    }

    [Fact]
    public async Task ArabicOnlyTextNeedsNoModel()
    {
        const string source = "المساحة المطلوبة 24 مترًا مربعًا";
        Assert.Equal(source, await ArabicSummary.TranslateAsync(source,CancellationToken.None));
    }

    [Fact]
    public async Task PreservesDimensionsDatesAndAreas()
    {
        const string source="Stand 6 x 4 m\n\nArea 24 m²\nDeliver on 12 March 2027 at 6:30 PM.\nAllow 24 hours for power 32A 3-phase.";
        var result=await ArabicSummary.TranslateAsync(source,default,(_,_,input,_)=>{
            Assert.DoesNotContain("2027",input);
            Assert.DoesNotContain("hours",input);
            Assert.DoesNotContain("32A",input);
            return Task.FromResult("""{"line1":"جناح [[1]]","line2":"المساحة [[1]]","line3":"التسليم في [[1]] الساعة [[2]]","line4":"خصص [[1]] للطاقة [[2]] [[3]]"}""");
        });
        Assert.Equal("جناح 6 x 4 m\n\nالمساحة 24 m²\nالتسليم في 12 March 2027 الساعة 6:30 PM\nخصص 24 hours للطاقة 32A 3-phase",result);
    }

    [Theory]
    [InlineData("المساحة 25 m²")]
    [InlineData("المساحة غير محددة")]
    [InlineData("Area 24 m²")]
    [InlineData("")]
    [InlineData("المساحة 24 mm")]
    [InlineData("المساحة [[2]]")]
    [InlineData("المساحة [[1]] [[1]]")]
    public async Task RejectsChangedFactsAndEmptyOrUntranslatedAnswers(string answer)
    {
        int attempts=0;
        await Assert.ThrowsAsync<InvalidOperationException>(()=>ArabicSummary.TranslateAsync("Area 24 m²",default,
            (_,_,_,_)=>{ attempts++; return Task.FromResult(JsonSerializer.Serialize(new {line1=answer})); }));
        Assert.Equal(2,attempts);
    }

    [Fact]
    public async Task MissingKeyRetriesOnlyThatSentence()
    {
        int calls=0;
        var result=await ArabicSummary.TranslateAsync("Design a stand. Add lighting.\r\n\r\nProvide 2 screens.",default,
            (_,_,input,_)=>{
                if (++calls==1) return Task.FromResult("""{"line1":"صمم جناحاً.","line3":"وفر [[1]] شاشات."}""");
                Assert.Equal("""{"line1":"Add lighting."}""",input);
                return Task.FromResult("""{"line1":"أضف الإضاءة."}""");
            });
        Assert.Equal(2,calls);
        Assert.Equal("صمم جناحاً. أضف الإضاءة.\r\n\r\nوفر 2 شاشات.",result);
    }

    [Fact]
    public async Task APartialBatchRetainsCorrectKeysAndRetriesOnlyChangedNumbers()
    {
        int calls=0;
        var result=await ArabicSummary.TranslateAsync("Height 4 m\nWidth 6 m",default,
            (_,_,input,_)=>{
                if (++calls==1) return Task.FromResult("""{"line1":"الارتفاع [[1]]","line2":"العرض [[2]]"}""");
                Assert.DoesNotContain("Height",input);
                return Task.FromResult("""{"line1":"العرض [[1]]"}""");
            });
        Assert.Equal(2,calls);
        Assert.Equal("الارتفاع 4 m\nالعرض 6 m",result);
    }

    [Theory]
    [InlineData("Handover 24 hours before opening","أسبوع [[1]]","التسليم قبل الافتتاح بـ [[1]]","التسليم قبل الافتتاح بـ 24 hours")]
    [InlineData("Matte white panel","لوح أبيض لامع","لوح أبيض مطفي","لوح أبيض مطفي")]
    public async Task ConflictingTermsAreRetried(string input,string bad,string good,string expected)
    {
        int calls=0;
        var result=await ArabicSummary.TranslateAsync(input+"\nSign",default,
            (_,_,_,_)=>Task.FromResult(JsonSerializer.Serialize(new { line1=++calls==1?bad:good,line2="لافتة" })));
        Assert.Equal(expected+"\nلافتة",result);
        Assert.Equal(2,calls);
    }

    [Fact]
    public async Task CancellationStopsFurtherBatches()
    {
        using var cts=new CancellationTokenSource();
        int calls=0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>ArabicSummary.TranslateAsync("First\nSecond",cts.Token,
            (_,_,_,_)=>{ calls++; cts.Cancel(); return Task.FromResult("{}"); }));
        Assert.Equal(1,calls);
    }
}
