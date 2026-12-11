using BloodLink.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static BloodLink.Api.Core.CoreEndpoints;

namespace BloodLink.Api.Core;

internal static class DirectoryEndpoints
{
    internal static void Map(RouteGroupBuilder admin)
    {
        admin.MapGet("/users", Users);
        admin.MapPut("/hospitals/{hospitalId:long}", (long hospitalId, HospitalInput input,
            BloodLinkDbContext db, TimeProvider clock, CancellationToken ct) => SaveHospital(hospitalId, input, db, clock, ct));
        admin.MapGet("/hospitals/{hospitalId:long}/verifiers", Staff);
    }

    private static async Task<IResult> Users(string? q, long? afterId, int? limit, BloodLinkDbContext db, CancellationToken ct)
    {
        q = q?.Trim();
        if (q?.Length > 100)
            return Results.BadRequest();
        return Results.Ok(await db.Users.AsNoTracking().Where(row => !row.IsSuspended && row.Id > (afterId ?? 0) &&
                (q == null || row.DisplayName.Contains(q) || row.Email.Contains(q)))
            .OrderBy(row => row.Id).Take(PageSize(limit))
            .Select(row => new { row.Id, row.DisplayName, row.Email }).ToListAsync(ct));
    }

    private static async Task<IResult> Staff(long hospitalId, BloodLinkDbContext db, CancellationToken ct) =>
        Results.Ok(await (from assignment in db.HospitalVerifiers
            join user in db.Users on assignment.UserId equals user.Id
            where assignment.HospitalId == hospitalId
            orderby user.DisplayName, user.Id
            select new { user.Id, user.DisplayName, user.Email }).ToListAsync(ct));
}
