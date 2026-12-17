using System.ComponentModel.DataAnnotations;
using BagusErp.Abstractions;

namespace BagusErp.Crm.Domain;

/// <summary>An e-mail to partners who accept newsletters. Posting sends it; each mail has a link to stop receiving them.</summary>
[ErpType("campaigns", "E-mail campaigns", Prefix = "CMP", Icon = "Campaign")]
public sealed class Campaign : Document
{
    [Field("Subject", Order = 1, List = true, Required = true), MaxLength(200)] public string Subject { get; set; } = "";
    [Field("Text", Order = 2, Required = true, Multiline = true)] public string Body { get; set; } = "";
    [Field("Only customers", Order = 3)] public bool CustomersOnly { get; set; } = true;
    [Field("Only in city", Order = 4), MaxLength(128)] public string? City { get; set; }
    [Field("Sent to", Order = 100, List = true, ReadOnly = true)] public int Sent { get; set; }
}

public enum QuestionKind { Rating, Choice, Text }

/// <summary>Questions anyone with the link can answer.</summary>
[ErpType("surveys", "Surveys", Icon = "Poll")]
public sealed class Survey : MasterEntity
{
    [Field("Introduction", Order = 1, Multiline = true)] public string? Introduction { get; set; }
    [Field("Link", Order = 2, ReadOnly = true), MaxLength(512)] public string? Link { get; set; }
    [MaxLength(64)] public string Token { get; set; } = "";
    public List<SurveyQuestion> Lines { get; set; } = [];
}

public sealed class SurveyQuestion : DocumentLine
{
    [Field("Question", Order = 1, Required = true)] public string Question { get; set; } = "";
    [Field("Answer", Order = 2)] public QuestionKind Kind { get; set; }
    /// <summary>For a choice: the options, separated by commas.</summary>
    [Field("Options", Order = 3)] public string? Options { get; set; }
}

[ErpType("survey-responses", "Survey answers", ReadOnly = true, Icon = "QuestionAnswer")]
public sealed class SurveyResponse : MasterEntity
{
    [Field("Survey", Order = 1, List = true, Ref = "surveys")] public Guid SurveyId { get; set; }
    [Field("Answered at", Order = 2, List = true)] public DateTime At { get; set; }
    /// <summary>Line number → answer, as JSON.</summary>
    [Field("Answers", Order = 3, Multiline = true)] public string Answers { get; set; } = "{}";
}
