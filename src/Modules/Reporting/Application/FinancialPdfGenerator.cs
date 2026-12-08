using LedgerFlow.Modules.Ledger.Application;
using LedgerFlow.Modules.Payments.Application;
using LedgerFlow.Modules.Reconciliation.Application;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace LedgerFlow.Modules.Reporting.Application;

public sealed class FinancialPdfGenerator
{
    static FinancialPdfGenerator()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public byte[] GenerateTrialBalancePdf(TrialBalanceDto trialBalance, string companyName)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(36);
                page.DefaultTextStyle(x => x.FontSize(9.5f).FontColor(Colors.Grey.Darken4));

                page.Header().Column(col =>
                {
                    col.Item().Row(row =>
                    {
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text("LEDGERFLOW").FontSize(16).Bold().FontColor(Colors.Indigo.Darken3);
                            c.Item().Text("Double-Entry General Ledger — Trial Balance Report").FontSize(11).SemiBold();
                            c.Item().Text(companyName).FontSize(9.5f).FontColor(Colors.Grey.Darken1);
                        });
                        row.ConstantItem(170).AlignRight().Column(c =>
                        {
                            c.Item().Text($"Generated: {trialBalance.GeneratedAtUtc:yyyy-MM-dd HH:mm} UTC").FontSize(8.5f);
                            c.Item().Text($"Currency: {trialBalance.Currency}").FontSize(8.5f);
                            c.Item().Text(trialBalance.IsBalanced ? "STATUS: BALANCED" : "STATUS: OUT OF BALANCE")
                                .FontSize(9).Bold()
                                .FontColor(trialBalance.IsBalanced ? Colors.Green.Darken2 : Colors.Red.Darken2);
                        });
                    });
                    col.Item().PaddingTop(8).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                });

                page.Content().PaddingVertical(14).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(60);
                        columns.RelativeColumn(3);
                        columns.RelativeColumn(1.4f);
                        columns.RelativeColumn(1.5f);
                        columns.RelativeColumn(1.5f);
                        columns.RelativeColumn(1.5f);
                    });

                    table.Header(header =>
                    {
                        static IContainer HeaderCell(IContainer c) => c.Background(Colors.Indigo.Darken3).Padding(6);
                        header.Cell().Element(HeaderCell).Text("Code").FontColor(Colors.White).Bold();
                        header.Cell().Element(HeaderCell).Text("Account Name").FontColor(Colors.White).Bold();
                        header.Cell().Element(HeaderCell).Text("Type").FontColor(Colors.White).Bold();
                        header.Cell().Element(HeaderCell).AlignRight().Text("Total Debit").FontColor(Colors.White).Bold();
                        header.Cell().Element(HeaderCell).AlignRight().Text("Total Credit").FontColor(Colors.White).Bold();
                        header.Cell().Element(HeaderCell).AlignRight().Text("Net Balance").FontColor(Colors.White).Bold();
                    });

                    var index = 0;
                    foreach (var row in trialBalance.Rows)
                    {
                        var bg = index++ % 2 == 0 ? Colors.White : Colors.Grey.Lighten4;
                        IContainer RowCell(IContainer c) => c.Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(5);

                        table.Cell().Element(RowCell).Text(row.AccountCode).SemiBold();
                        table.Cell().Element(RowCell).Text(row.AccountName);
                        table.Cell().Element(RowCell).Text(row.AccountType);
                        table.Cell().Element(RowCell).AlignRight().Text($"{row.TotalDebit:N2}");
                        table.Cell().Element(RowCell).AlignRight().Text($"{row.TotalCredit:N2}");
                        table.Cell().Element(RowCell).AlignRight().Text($"{row.NetBalance:N2}").SemiBold();
                    }

                    static IContainer TotalCell(IContainer c) => c.Background(Colors.Indigo.Lighten5).BorderTop(1.5f).BorderColor(Colors.Indigo.Darken3).Padding(6);
                    table.Cell().ColumnSpan(3).Element(TotalCell).Text("GRAND TOTALS").Bold();
                    table.Cell().Element(TotalCell).AlignRight().Text($"{trialBalance.GrandTotalDebit:N2}").Bold();
                    table.Cell().Element(TotalCell).AlignRight().Text($"{trialBalance.GrandTotalCredit:N2}").Bold();
                    table.Cell().Element(TotalCell).AlignRight().Text(trialBalance.IsBalanced ? "0.00 Diff" : "ALERT").Bold();
                });

                page.Footer().AlignCenter().Text(x =>
                {
                    x.Span("LedgerFlow Financial Automation Platform • Immutable Double-Entry Audit Trail • Page ");
                    x.CurrentPageNumber();
                    x.Span(" / ");
                    x.TotalPages();
                });
            });
        }).GeneratePdf();
    }

    public byte[] GenerateReconciliationReportPdf(ReconciliationSummaryDto summary, string companyName)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(30);
                page.DefaultTextStyle(x => x.FontSize(9f).FontColor(Colors.Grey.Darken4));

                page.Header().Column(col =>
                {
                    col.Item().Row(row =>
                    {
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text("LEDGERFLOW — BANK RECONCILIATION & DISCREPANCY REPORT").FontSize(14).Bold().FontColor(Colors.Indigo.Darken3);
                            c.Item().Text($"{companyName} • Generated {summary.GeneratedAtUtc:yyyy-MM-dd HH:mm} UTC").FontSize(9).FontColor(Colors.Grey.Darken1);
                        });
                        row.ConstantItem(220).AlignRight().Column(c =>
                        {
                            c.Item().Text($"Match Rate: {summary.MatchRatePercent:N2}%").FontSize(11).Bold().FontColor(Colors.Indigo.Darken2);
                            c.Item().Text($"Matched: {summary.AutoMatchedCount + summary.ManualMatchedCount} | Discrepancies: {summary.DiscrepancyCount} | Unmatched Payments: {summary.UnmatchedPaymentsCount}").FontSize(8.5f);
                        });
                    });
                    col.Item().PaddingTop(6).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                });

                page.Content().PaddingVertical(12).Column(col =>
                {
                    col.Item().PaddingBottom(6).Text("1. Bank Statement Transactions & Match Outcomes").FontSize(11).Bold();
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(c =>
                        {
                            c.ConstantColumn(85);
                            c.ConstantColumn(75);
                            c.RelativeColumn(1.6f);
                            c.RelativeColumn(2f);
                            c.ConstantColumn(80);
                            c.ConstantColumn(80);
                            c.RelativeColumn(1.8f);
                        });

                        table.Header(h =>
                        {
                            static IContainer H(IContainer x) => x.Background(Colors.Indigo.Darken3).Padding(5);
                            h.Cell().Element(H).Text("External ID").FontColor(Colors.White).Bold();
                            h.Cell().Element(H).Text("Date").FontColor(Colors.White).Bold();
                            h.Cell().Element(H).Text("Counterparty").FontColor(Colors.White).Bold();
                            h.Cell().Element(H).Text("Reference").FontColor(Colors.White).Bold();
                            h.Cell().Element(H).AlignRight().Text("Amount").FontColor(Colors.White).Bold();
                            h.Cell().Element(H).Text("Status").FontColor(Colors.White).Bold();
                            h.Cell().Element(H).Text("Strategy / Discrepancy").FontColor(Colors.White).Bold();
                        });

                        foreach (var tx in summary.BankTransactions)
                        {
                            var isDisc = tx.Status == "Discrepancy";
                            var bg = isDisc ? Colors.Red.Lighten5 : Colors.White;
                            IContainer Cell(IContainer x) => x.Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4);

                            table.Cell().Element(Cell).Text(tx.ExternalTransactionId).SemiBold();
                            table.Cell().Element(Cell).Text(tx.TransactionDateUtc.ToString("yyyy-MM-dd"));
                            table.Cell().Element(Cell).Text(tx.CounterpartyName);
                            table.Cell().Element(Cell).Text(tx.ReferenceText);
                            table.Cell().Element(Cell).AlignRight().Text($"{tx.Amount:N2} {tx.Currency}");
                            table.Cell().Element(Cell).Text(tx.Status).FontColor(isDisc ? Colors.Red.Darken2 : Colors.Green.Darken2).SemiBold();
                            table.Cell().Element(Cell).Text(isDisc ? $"{tx.DiscrepancyType}: {tx.DiscrepancyDetails}" : (tx.MatchStrategy ?? "-"));
                        }
                    });

                    if (summary.UnmatchedPayments.Count > 0)
                    {
                        col.Item().PaddingTop(14).PaddingBottom(6).Text("2. Executed Payments Pending Bank Clearing (Unmatched Payments)").FontSize(11).Bold();
                        col.Item().Table(table =>
                        {
                            table.ColumnsDefinition(c =>
                            {
                                c.RelativeColumn(1.2f);
                                c.RelativeColumn(1.2f);
                                c.RelativeColumn(2f);
                                c.RelativeColumn(1.2f);
                                c.RelativeColumn(1f);
                            });

                            table.Header(h =>
                            {
                                static IContainer H(IContainer x) => x.Background(Colors.Amber.Darken3).Padding(5);
                                h.Cell().Element(H).Text("Payment Ref").FontColor(Colors.White).Bold();
                                h.Cell().Element(H).Text("Invoice #").FontColor(Colors.White).Bold();
                                h.Cell().Element(H).Text("Beneficiary").FontColor(Colors.White).Bold();
                                h.Cell().Element(H).AlignRight().Text("Amount").FontColor(Colors.White).Bold();
                                h.Cell().Element(H).AlignRight().Text("Age (Days)").FontColor(Colors.White).Bold();
                            });

                            foreach (var p in summary.UnmatchedPayments)
                            {
                                static IContainer Cell(IContainer x) => x.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4);
                                table.Cell().Element(Cell).Text(p.PaymentReference).SemiBold();
                                table.Cell().Element(Cell).Text(p.InvoiceNumber);
                                table.Cell().Element(Cell).Text(p.BeneficiaryName);
                                table.Cell().Element(Cell).AlignRight().Text($"{p.Amount:N2} {p.Currency}");
                                table.Cell().Element(Cell).AlignRight().Text($"{p.DaysSinceExecution}d");
                            }
                        });
                    }
                });

                page.Footer().AlignCenter().Text("LedgerFlow Financial Automation Platform — Automated Reconciliation Engine");
            });
        }).GeneratePdf();
    }

    public byte[] GeneratePaymentVoucherPdf(PaymentOrderDto payment, string companyName)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A5.Landscape());
                page.Margin(28);
                page.DefaultTextStyle(x => x.FontSize(9.5f));

                page.Header().Column(col =>
                {
                    col.Item().Text("LEDGERFLOW — PAYMENT EXECUTION VOUCHER").FontSize(13).Bold().FontColor(Colors.Indigo.Darken3);
                    col.Item().Text(companyName).FontSize(9).FontColor(Colors.Grey.Darken1);
                    col.Item().PaddingTop(6).LineHorizontal(1).LineColor(Colors.Indigo.Darken3);
                });

                page.Content().PaddingVertical(14).Column(col =>
                {
                    col.Spacing(6);
                    void Field(string label, string value)
                    {
                        col.Item().Row(r =>
                        {
                            r.ConstantItem(150).Text(label).SemiBold().FontColor(Colors.Grey.Darken2);
                            r.RelativeItem().Text(value);
                        });
                    }

                    Field("Payment Reference:", payment.PaymentReference);
                    Field("Invoice Number:", payment.InvoiceNumber);
                    Field("Beneficiary:", payment.BeneficiaryName);
                    Field("Beneficiary IBAN:", payment.BeneficiaryIban);
                    Field("Amount:", $"{payment.Amount:N2} {payment.Currency}");
                    Field("Method / Status:", $"{payment.Method} / {payment.Status}");
                    Field("Idempotency Key:", payment.IdempotencyKey);
                    Field("Executed At (UTC):", payment.ExecutedAtUtc?.ToString("yyyy-MM-dd HH:mm:ss") ?? "Pending");
                    Field("Ledger Journal ID:", payment.LedgerJournalEntryId?.ToString() ?? "-");
                    Field("Reconciled:", payment.IsReconciled ? "YES" : "NO");
                });

                page.Footer().AlignCenter().Text("Cryptographically Audited • Non-Destructive Financial Ledger");
            });
        }).GeneratePdf();
    }
}
