using BpBastion.Application.Reports;
using BpBastion.Domain.Analysis;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BpBastion.Infrastructure.Reports.Pdf;

/// <summary>
/// The doctor report (spec 3.5): A4, Polish. Sections: summary with home averages (flagged "wstępne" per BR-6 when
/// preliminary), chart, class distribution, variability (only when BR-8 is met), alerts, daily table, notes.
/// The disclaimer is in the footer, so it is on every page. Values appear only inside this document.
/// </summary>
internal sealed class DoctorReportDocument(DoctorReportData data, DateOnly generatedOn) : IDocument
{
    private const string Muted = "#555555";
    private const string Line = "#BBBBBB";
    private const string HeadBackground = "#EEF2F7";
    private const string PreliminaryBackground = "#FFF1CC";
    private const string PreliminaryText = "#5C3B00";

    private readonly ReportSummary _s = data.Summary;

    public DocumentMetadata GetMetadata() => new()
    {
        Title = $"BP Bastion – raport {ReportText.Period(_s.From, _s.To)}",
        Author = "BP Bastion",
        Subject = "Raport z domowych pomiarów ciśnienia tętniczego",
        Language = "pl-PL",
    };

    public void Compose(IDocumentContainer container) =>
        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(30, Unit.Point);
            page.DefaultTextStyle(t => t.FontSize(9).FontColor("#111111"));

            page.Header().PaddingBottom(6).BorderBottom(0.5f).BorderColor(Line).Row(row =>
            {
                row.RelativeItem().Text("BP Bastion · raport pomiarów ciśnienia").FontSize(8).FontColor(Muted);
                row.AutoItem().Text(ReportText.Period(_s.From, _s.To)).FontSize(8).FontColor(Muted);
            });

            page.Content().PaddingVertical(8).Column(col =>
            {
                col.Spacing(10);
                col.Item().Element(Title);
                col.Item().Element(Averages);
                col.Item().Element(Chart);
                col.Item().Element(Classes);
                if (data.Variability.IsSufficient)
                {
                    col.Item().Element(Variability);
                }

                col.Item().Element(Alerts);
                col.Item().Element(DailyTable);
                col.Item().Element(Notes);
            });

            page.Footer().BorderTop(0.5f).BorderColor(Line).PaddingTop(4).Column(col =>
            {
                col.Item().Text(ReportText.Disclaimer).FontSize(8).Italic();
                col.Item().AlignRight().Text(t =>
                {
                    t.DefaultTextStyle(s => s.FontSize(8).FontColor(Muted));
                    t.Span("Strona ");
                    t.CurrentPageNumber();
                    t.Span(" z ");
                    t.TotalPages();
                });
            });
        });

    private void Title(IContainer c) => c.Column(col =>
    {
        col.Spacing(2);
        col.Item().Text("Raport z domowych pomiarów ciśnienia tętniczego").FontSize(16).SemiBold();
        col.Item().Text(t =>
        {
            t.Span("Użytkownik: ").FontColor(Muted);
            t.Span(data.DisplayName).SemiBold();
        });
        col.Item().Text(t =>
        {
            t.Span("Zakres: ").FontColor(Muted);
            t.Span(ReportText.Period(_s.From, _s.To)).SemiBold();
            t.Span($" ({_s.DaysInRange} {ReportText.DaysWord(_s.DaysInRange)}, w tym {_s.DaysWithData} z pomiarami; {_s.ReadingCount} odczytów w {_s.SessionCount} sesjach)")
                .FontColor(Muted);
        });
        col.Item().Text($"Wygenerowano: {ReportText.Date(generatedOn)}").FontColor(Muted);
    });

    private void Averages(IContainer c) => c.Column(col =>
    {
        col.Spacing(4);
        col.Item().Element(SectionTitle("Średnie domowe"));

        if (_s.Systolic is null || _s.Diastolic is null)
        {
            col.Item().Text("Brak odczytów do obliczenia średniej: pierwszy dzień z pomiarami jest wyłączony ze średnich, a w wybranym zakresie nie ma kolejnych.");
            return;
        }

        col.Item().Border(0.5f).BorderColor(Line).Padding(8).Column(box =>
        {
            box.Spacing(4);
            box.Item().Row(row =>
            {
                row.AutoItem().Text(t =>
                {
                    t.Span(ReportText.Pair(_s.Systolic, _s.Diastolic)).FontSize(22).SemiBold();
                    t.Span(" mmHg").FontSize(10).FontColor(Muted);
                });
                if (_s.IsPreliminary)
                {
                    row.AutoItem().PaddingLeft(10).AlignMiddle().Background(PreliminaryBackground).PaddingHorizontal(6).PaddingVertical(2)
                        .Text(ReportText.Preliminary.ToUpperInvariant()).FontSize(9).SemiBold().FontColor(PreliminaryText);
                }
            });

            box.Item().Text(t =>
            {
                t.Span($"Tętno: {ReportText.Num(_s.Pulse)} /min   ·   Ciśnienie tętna: {ReportText.Num(_s.PulsePressure)} mmHg");
                if (_s.Classification is { } cls)
                {
                    t.Span($"   ·   Klasa średniej: {ReportText.Class(cls)}").SemiBold();
                }
            });

            box.Item().Text($"Średnia z {_s.IncludedReadingCount} odczytów; pierwszy dzień z pomiarami ({(_s.ExcludedDate is { } d ? ReportText.Date(d) : "–")}) "
                + "nie jest wliczany, zgodnie z protokołem pomiarów domowych.").FontSize(8).FontColor(Muted);

            if (_s.IsPreliminary)
            {
                box.Item().Text($"Średnia ma status „{ReportText.Preliminary}”: po wyłączeniu pierwszego dnia zostało mniej niż 12 odczytów, a protokół zaleca co najmniej 12.")
                    .FontSize(8).SemiBold().FontColor(PreliminaryText);
            }

            box.Item().Text($"Kompletność protokołu (maks. 2 odczyty na sesję, 2 sesje dziennie): {ReportText.Percent(_s.Completeness)}.")
                .FontSize(8).FontColor(Muted);
        });
    });

    private void Chart(IContainer c)
    {
        if (data.Days.Count == 0)
        {
            return;
        }

        var chart = new ReportChartSvg(data);
        c.Column(col =>
        {
            col.Spacing(4);
            col.Item().Element(SectionTitle("Wykres średnich dziennych"));
            col.Item().Width(ReportChartSvg.Width).Height(ReportChartSvg.Height).Layers(layers =>
            {
                layers.PrimaryLayer().Svg(chart.Build());

                foreach (var tick in chart.YTicks())
                {
                    layers.Layer().OffsetY(chart.Y(tick) - 5).Width(ReportChartSvg.Left - 4).AlignRight()
                        .Text(((int)tick).ToString(System.Globalization.CultureInfo.InvariantCulture)).FontSize(7).FontColor(Muted);
                }

                foreach (var date in chart.XTicks())
                {
                    layers.Layer().OffsetX(chart.X(date) - 20).OffsetY(ReportChartSvg.Height - ReportChartSvg.Bottom + 4).Width(40).AlignCenter()
                        .Text(ReportText.ShortDate(date)).FontSize(7).FontColor(Muted);
                }
            });

            col.Item().Row(row =>
            {
                row.Spacing(10);
                LegendItem(row, ReportChartSvg.Swatch("circle", "#0072B2", filled: true), "skurczowe (SBP)");
                LegendItem(row, ReportChartSvg.Swatch("square", "#D55E00", filled: true), "rozkurczowe (DBP)");
                LegendItem(row, ReportChartSvg.Swatch("dash", "#7A7A7A", filled: true), $"progi klasy „podwyższone” ({_s.Thresholds.ElevatedSystolicFrom} / {_s.Thresholds.ElevatedDiastolicFrom} mmHg)");
                LegendItem(row, ReportChartSvg.Swatch("circle", "#555555", filled: false), "pierwszy dzień, niewliczony do średnich");
            });
        });
    }

    // Marker glyphs are drawn, not typed: the embedded Lato font has no geometric-shape characters.
    private static void LegendItem(RowDescriptor row, string svg, string label) =>
        row.AutoItem().Row(item =>
        {
            item.Spacing(3);
            item.AutoItem().Width(ReportChartSvg.SwatchSize).Height(8).AlignMiddle().Svg(svg);
            item.AutoItem().Text(label).FontSize(7.5f).FontColor(Muted);
        });

    private void Classes(IContainer c) => c.Column(col =>
    {
        col.Spacing(4);
        col.Item().Element(SectionTitle("Rozkład dni według klasy średniej dziennej"));
        col.Item().Text(
            $"Poniżej progów (< {_s.Thresholds.NormalSystolicBelow}/{_s.Thresholds.NormalDiastolicBelow}): {data.Classes.Normal} {ReportText.DaysWord(data.Classes.Normal)}   ·   "
            + $"pośrednie: {data.Classes.Borderline} {ReportText.DaysWord(data.Classes.Borderline)}   ·   "
            + $"podwyższone (≥ {_s.Thresholds.ElevatedSystolicFrom} lub ≥ {_s.Thresholds.ElevatedDiastolicFrom}): {data.Classes.Elevated} {ReportText.DaysWord(data.Classes.Elevated)}");
    });

    private void Variability(IContainer c) => c.Column(col =>
    {
        var v = data.Variability;
        col.Spacing(4);
        col.Item().Element(SectionTitle("Zmienność dzień do dnia"));
        col.Item().Text($"Na podstawie średnich dziennych z {v.DayCount} dni z pomiarami.").FontSize(8).FontColor(Muted);
        col.Item().Table(table =>
        {
            table.ColumnsDefinition(cd =>
            {
                cd.RelativeColumn(1.4f);
                cd.RelativeColumn();
                cd.RelativeColumn();
                cd.RelativeColumn();
            });
            table.Header(h =>
            {
                h.Cell().Element(HeadCell).Text(string.Empty);
                h.Cell().Element(HeadCell).AlignRight().Text("SD (mmHg)");
                h.Cell().Element(HeadCell).AlignRight().Text("CV (%)");
                h.Cell().Element(HeadCell).AlignRight().Text("ARV (mmHg)");
            });
            VariabilityRow(table, "Skurczowe (SBP)", v.Systolic);
            VariabilityRow(table, "Rozkurczowe (DBP)", v.Diastolic);
        });
    });

    private static void VariabilityRow(TableDescriptor table, string label, VariabilityIndicesData? v)
    {
        table.Cell().Element(BodyCell).Text(label);
        table.Cell().Element(BodyCell).AlignRight().Text(ReportText.Num(v?.Sd));
        table.Cell().Element(BodyCell).AlignRight().Text(ReportText.Num(v?.Cv));
        table.Cell().Element(BodyCell).AlignRight().Text(ReportText.Num(v?.Arv));
    }

    private void Alerts(IContainer c) => c.Column(col =>
    {
        col.Spacing(4);
        col.Item().Element(SectionTitle("Alerty w tym okresie"));
        if (data.Alerts.Count == 0)
        {
            col.Item().Text("Brak alertów.");
            return;
        }

        col.Item().Table(table =>
        {
            table.ColumnsDefinition(cd =>
            {
                cd.ConstantColumn(88);
                cd.ConstantColumn(66);
                cd.RelativeColumn();
                cd.ConstantColumn(78);
            });
            table.Header(h =>
            {
                h.Cell().Element(HeadCell).Text("Okres danych");
                h.Cell().Element(HeadCell).Text("Ważność");
                h.Cell().Element(HeadCell).Text("Opis");
                h.Cell().Element(HeadCell).Text("Status");
            });
            foreach (var a in data.Alerts)
            {
                table.Cell().Element(BodyCell).Text(ReportText.Period(a.WindowFrom, a.WindowTo));
                table.Cell().Element(BodyCell).Text(ReportText.Severity(a.Severity)).SemiBold();
                table.Cell().Element(BodyCell).Column(cell =>
                {
                    cell.Item().Text(ReportText.Detector(a.DetectorId)).SemiBold();
                    cell.Item().Text(a.Explanation);
                });
                table.Cell().Element(BodyCell).Text(ReportText.Status(a.Status));
            }
        });
    });

    private void DailyTable(IContainer c) => c.Column(col =>
    {
        col.Spacing(4);
        col.Item().Element(SectionTitle("Pomiary dzień po dniu (średnie dzienne)"));
        if (data.Days.Count == 0)
        {
            col.Item().Text("Brak pomiarów w wybranym zakresie.");
            return;
        }

        col.Item().Table(table =>
        {
            table.ColumnsDefinition(cd =>
            {
                cd.RelativeColumn(1.5f);
                cd.RelativeColumn(0.8f);
                cd.RelativeColumn(1.5f);
                cd.RelativeColumn(0.9f);
                cd.RelativeColumn(0.9f);
                cd.RelativeColumn(1.4f);
                cd.RelativeColumn(1.4f);
                cd.RelativeColumn(1.3f);
            });
            table.Header(h =>
            {
                h.Cell().Element(HeadCell).Text("Data");
                h.Cell().Element(HeadCell).AlignRight().Text("Odczyty");
                h.Cell().Element(HeadCell).AlignRight().Text("SBP/DBP");
                h.Cell().Element(HeadCell).AlignRight().Text("Tętno");
                h.Cell().Element(HeadCell).AlignRight().Text("PP");
                h.Cell().Element(HeadCell).AlignRight().Text("Rano");
                h.Cell().Element(HeadCell).AlignRight().Text("Wieczór");
                h.Cell().Element(HeadCell).Text("Klasa");
            });

            foreach (var d in data.Days)
            {
                table.Cell().Element(BodyCell).Text(ReportText.Date(d.Date) + (d.IsExcluded ? " *" : string.Empty));
                table.Cell().Element(BodyCell).AlignRight().Text(d.ReadingCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                table.Cell().Element(BodyCell).AlignRight().Text(ReportText.Pair(d.Systolic, d.Diastolic));
                table.Cell().Element(BodyCell).AlignRight().Text(ReportText.Num(d.Pulse, 0));
                table.Cell().Element(BodyCell).AlignRight().Text(ReportText.Num(d.PulsePressure, 0));
                table.Cell().Element(BodyCell).AlignRight().Text(ReportText.Pair(d.MorningSystolic, d.MorningDiastolic));
                table.Cell().Element(BodyCell).AlignRight().Text(ReportText.Pair(d.EveningSystolic, d.EveningDiastolic));
                table.Cell().Element(BodyCell).Text(ReportText.Class(d.Classification));
            }
        });

        col.Item().Text("* Pierwszy dzień z pomiarami: pokazany, ale niewliczany do średnich domowych. PP – ciśnienie tętna (SBP − DBP) w mmHg.")
            .FontSize(8).FontColor(Muted);
    });

    private void Notes(IContainer c) => c.Column(col =>
    {
        col.Spacing(2);
        col.Item().Element(SectionTitle("Uwagi"));
        col.Item().Text(
            "Pomiary wykonywał sam użytkownik w domu, w stałych porach (rano i wieczorem, do trzech odczytów w sesji). "
            + "Klasy mają charakter orientacyjny i wynikają z progów ustawionych w aplikacji, nie z oceny klinicznej. "
            + "Raport wygenerowano automatycznie i nie zastępuje konsultacji lekarskiej.").FontSize(8).FontColor(Muted);
    });

    private static Action<IContainer> SectionTitle(string text) => c =>
        c.BorderBottom(0.5f).BorderColor(Line).PaddingBottom(2).Text(text).FontSize(11).SemiBold();

    private static IContainer HeadCell(IContainer c) =>
        c.Background(HeadBackground).BorderBottom(0.5f).BorderColor(Line).PaddingVertical(3).PaddingHorizontal(4).DefaultTextStyle(t => t.SemiBold().FontSize(8));

    private static IContainer BodyCell(IContainer c) =>
        c.BorderBottom(0.25f).BorderColor(Line).PaddingVertical(2.5f).PaddingHorizontal(4).DefaultTextStyle(t => t.FontSize(8.5f));
}
