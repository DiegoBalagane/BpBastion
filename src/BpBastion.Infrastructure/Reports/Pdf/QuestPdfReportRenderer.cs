using BpBastion.Application.Reports;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace BpBastion.Infrastructure.Reports.Pdf;

/// <summary>
/// <see cref="IReportRenderer"/> on QuestPDF. Licence: the Community License v3 applies (individual / OSI-licensed
/// open-source use, see ADR 0023); it is selected once, before the first document.
/// </summary>
internal sealed class QuestPdfReportRenderer : IReportRenderer
{
    static QuestPdfReportRenderer() => QuestPDF.Settings.License = LicenseType.Community;

    public byte[] Render(DoctorReportData data, DateOnly generatedOn)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new DoctorReportDocument(data, generatedOn).GeneratePdf();
    }
}
