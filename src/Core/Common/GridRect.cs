using System.Text.Json.Serialization;

namespace HelveticRolls.Core.Common;

/// <summary>左上角及尺寸定义的半开矩形。宽或高为零表示空区域。</summary>
[method: JsonConstructor]
public readonly record struct GridRect(int X, int Y, int Width, int Height)
{
	public int X { get; } = X;
	public int Y { get; } = Y;
	public int Width { get; } = ValidateExtent(X, Width, nameof(Width));
	public int Height { get; } = ValidateExtent(Y, Height, nameof(Height));

	// int.MaxValue 也可作为最后一个格点，所以开区间端点需用 long。
	[JsonIgnore]
	public long RightExclusive => (long)X + Width;
	[JsonIgnore]
	public long BottomExclusive => (long)Y + Height;
	[JsonIgnore]
	public bool IsEmpty => Width == 0 || Height == 0;

	/// <summary>偶数尺寸取中间偏右、偏下的格点。空区域没有中心格。</summary>
	[JsonIgnore]
	public GridPoint Center => IsEmpty
		? throw new InvalidOperationException("An empty rectangle has no center cell.")
		: new(X + Width / 2, Y + Height / 2);

	public bool Contains(GridPoint point) =>
		point.X >= X && point.X < RightExclusive && point.Y >= Y && point.Y < BottomExclusive;

	public bool Intersects(GridRect other) =>
		!IsEmpty && !other.IsEmpty && X < other.RightExclusive && other.X < RightExclusive
		&& Y < other.BottomExclusive && other.Y < BottomExclusive;

	/// <summary>按行遍历所有格点，包含边界。</summary>
	public IEnumerable<GridPoint> Points() => Rows(X, Y, RightExclusive, BottomExclusive);

	/// <summary>按行遍历严格位于边界内侧的格点。</summary>
	public IEnumerable<GridPoint> InteriorPoints() =>
		Rows((long)X + 1, (long)Y + 1, RightExclusive - 1, BottomExclusive - 1);

	/// <summary>按行只访问外圈，单行和单列的角点也只返回一次。</summary>
	public IEnumerable<GridPoint> BoundaryPoints()
	{
		if (IsEmpty) yield break;
		for (long y = Y; y < BottomExclusive; y++)
		{
			if (y == Y || y == BottomExclusive - 1)
			{
				for (long x = X; x < RightExclusive; x++)
					yield return new((int)x, (int)y);
			}
			else
			{
				yield return new(X, (int)y);
				if (Width > 1) yield return new((int)(RightExclusive - 1), (int)y);
			}
		}
	}

	private static IEnumerable<GridPoint> Rows(long left, long top, long right, long bottom)
	{
		if (left >= right) yield break;
		for (long y = top; y < bottom; y++)
			for (long x = left; x < right; x++)
				yield return new((int)x, (int)y);
	}

	private static int ValidateExtent(int origin, int size, string name)
	{
		if (size < 0 || (long)origin + size > (long)int.MaxValue + 1)
			throw new ArgumentOutOfRangeException(name, "Dimensions must be nonnegative and all cell coordinates must be representable.");
		return size;
	}
}
