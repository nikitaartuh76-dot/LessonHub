using ASP_FINAL_PROJECT;
using ASP_FINAL_PROJECT.Services;
using System;

public class CatalogServiceTest
{
    [Theory]
    [InlineData(LessonStatus.Cancelled,LessonStatus.Published)]
    [InlineData(LessonStatus.Published,LessonStatus.Draft)]
    [InlineData(LessonStatus.Cancelled, LessonStatus.Draft)]
    public async Task ChangeStatusCheck(LessonStatus from, LessonStatus to)
    {
        var service = new CatalogService(null!, null!, null!);
        var lesson = new Lesson()
        {
            Status = from,
            Name = "Урок 1",
            Capacity = 100,
            CreationDate = DateTime.UtcNow,
            Description = "Description",
        };
       await Assert.ThrowsAsync<InvalidOperationException>(()=> service.ChangeStatusAsync(lesson, to, CancellationToken.None)) ;
    }
}