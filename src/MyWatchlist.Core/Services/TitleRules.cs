using System.Linq.Expressions;
using MyWatchlist.Data;

namespace MyWatchlist.Services;

/// <summary>Rules about titles, written once as database expressions (and combinable with <see cref="OrElse{T}"/>).</summary>
public static class TitleRules
{
    /// <summary>
    /// A seen series whose newest started season you haven't seen. Same rule as <see cref="TitleView.NewSeason"/>
    /// (kept in sync by a test).
    /// </summary>
    public static readonly Expression<Func<Title, bool>> HasUnseenNewSeason = t =>
        t.MediaType == MediaType.Tv && t.SeenAtUtc != null && t.LatestSeason != null
        && (t.SeenSeasons != null ? t.LatestSeason > t.SeenSeasons : t.LatestSeasonStartUtc > t.SeenAtUtc);

    public static readonly Expression<Func<Title, bool>> NotSeen = t => t.SeenAtUtc == null;

    public static Expression<Func<T, bool>> OrElse<T>(this Expression<Func<T, bool>> a, Expression<Func<T, bool>> b) =>
        Combine(a, b, Expression.OrElse);

    public static Expression<Func<T, bool>> AndAlso<T>(this Expression<Func<T, bool>> a, Expression<Func<T, bool>> b) =>
        Combine(a, b, Expression.AndAlso);

    private static Expression<Func<T, bool>> Combine<T>(Expression<Func<T, bool>> a, Expression<Func<T, bool>> b,
        Func<Expression, Expression, BinaryExpression> op)
    {
        var p = a.Parameters[0];
        var bBody = new Rebind(b.Parameters[0], p).Visit(b.Body);
        return Expression.Lambda<Func<T, bool>>(op(a.Body, bBody), p);
    }

    private sealed class Rebind(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }
}
