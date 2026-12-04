using System.Text.Json;
using EduLab_Contracts.DTOs.Support;
using Xunit;

namespace EduLab.Tests.Contracts;

public class SupportContractTests
{
    [Fact]
    public void SharedSupportMessage_PreservesWirePropertyNamesAndOptionalFields()
    {
        const string json = "{\"id\":7,\"conversationId\":3,\"senderId\":\"u1\",\"senderRole\":\"Learner\",\"content\":\"Hello\",\"createdAt\":\"2026-12-03T00:00:00Z\",\"isRead\":false}";
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        var message = JsonSerializer.Deserialize<SupportMessageDto>(json, options);

        Assert.NotNull(message);
        Assert.Equal("u1", message.SenderId);
        Assert.Equal("Hello", message.Content);
        using var serialized = JsonDocument.Parse(JsonSerializer.Serialize(message, options));
        Assert.Equal(7, serialized.RootElement.GetProperty("id").GetInt32());
        Assert.Equal("Learner", serialized.RootElement.GetProperty("senderRole").GetString());
    }

    [Fact]
    public void SharedConversation_DeserializesNestedMessages()
    {
        const string json = "{\"id\":3,\"subject\":\"Help\",\"status\":\"Open\",\"userId\":\"u1\",\"userName\":\"Learner\",\"userRole\":\"Learner\",\"messages\":[{\"id\":7,\"content\":\"Hello\"}]}";

        var detail = JsonSerializer.Deserialize<AdminSupportConversationDetailDto>(json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.NotNull(detail);
        Assert.Single(detail.Messages);
        Assert.Equal("Hello", detail.Messages[0].Content);
    }
}
