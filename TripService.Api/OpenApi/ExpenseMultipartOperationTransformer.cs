using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using TripService.Api.Controllers;

namespace TripService.Api.OpenApi;

// One OpenAPI operation per method/path. The JSON action is visible to ApiExplorer;
// describe the multipart action's alternate content type on the same operation.
public sealed class ExpenseMultipartOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (context.Description.ActionDescriptor is ControllerActionDescriptor action &&
            action.ControllerTypeInfo.AsType() == typeof(ExpensesController) &&
            action.ActionName == nameof(ExpensesController.Create) &&
            operation.RequestBody?.Content is { } content)
        {
            content["multipart/form-data"] = new OpenApiMediaType
            {
                Schema = new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    Required = new HashSet<string> { "expense", "file" },
                    AdditionalPropertiesAllowed = false,
                    Properties = new Dictionary<string, IOpenApiSchema>
                    {
                        ["expense"] = new OpenApiSchema
                        {
                            Type = JsonSchemaType.String,
                            Description = "Existing CreateExpenseRequest encoded as a JSON string."
                        },
                        ["file"] = new OpenApiSchema
                        {
                            Type = JsonSchemaType.String,
                            Format = "binary",
                            Description = "Single JPEG or PNG receipt (max 10 MiB)."
                        }
                    }
                }
            };
        }
        return Task.CompletedTask;
    }
}
