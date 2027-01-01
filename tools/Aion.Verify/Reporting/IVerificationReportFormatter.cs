using Aion.Verify.Models;

namespace Aion.Verify.Reporting;

public interface IVerificationReportFormatter
{
    string Format(VerificationReport report);
}
