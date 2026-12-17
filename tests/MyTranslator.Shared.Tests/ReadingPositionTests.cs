using MyTranslator.Shared.Services;

namespace MyTranslator.Shared.Tests;

public sealed class ReadingPositionTests
{
    [Fact]
    public void 旧修订和别的任务不能恢复当前位置()
    {
        var id = Guid.NewGuid();
        var position = new ReadingPosition(id, 2, 4, 1);
        Assert.Equal(4, position.Restore(id, 2));
        Assert.Null(position.Restore(id, 3));
        Assert.Null(position.Restore(Guid.NewGuid(), 2));
    }
}
