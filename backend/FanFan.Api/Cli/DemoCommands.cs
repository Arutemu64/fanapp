using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Cli;

public static partial class OperatorCli
{
    private const int DemoNominationIdBase = 900_000;
    private const int DemoParticipantIdBase = 901_000;

    private sealed record DemoParticipant(string Title, int VotingNumber);

    private sealed record DemoNomination(
        string Code,
        string Title,
        IReadOnlyList<DemoParticipant> Participants
    );

    private sealed record DemoScheduleRow(
        ScheduleEntryType Type,
        int? Number,
        string Title,
        int DurationSeconds,
        string? NominationTitle
    );

    private static readonly IReadOnlyList<DemoNomination> DemoNominations =
    [
        new(
            "demo-solo",
            "Одиночное дефиле",
            [
                new("Хацунэ Мику — Vocaloid", 1),
                new("Эдвард Элрик — Стальной алхимик", 2),
                new("Сейлор Мун — Сейлор Мун", 3),
                new("Тандзиро Камадо — Клинок, рассекающий демонов", 4),
            ]
        ),
        new(
            "demo-group",
            "Групповое дефиле",
            [
                new("Команда 7 — Наруто", 1),
                new("Отряд разведки — Атака титанов", 2),
                new("Класс 1-А — Моя геройская академия", 3),
            ]
        ),
        new(
            "demo-karaoke",
            "Караоке",
            [
                new("«A Cruel Angel's Thesis» — Евангелион", 1),
                new("«Gurenge» — Клинок, рассекающий демонов", 2),
                new("«Unravel» — Токийский гуль", 3),
            ]
        ),
    ];

    private static readonly IReadOnlyList<DemoScheduleRow> DemoSchedule =
    [
        new(ScheduleEntryType.BlockStart, null, "Открытие", 0, null),
        new(ScheduleEntryType.Event, 1, "Торжественное открытие фестиваля", 900, null),
        new(ScheduleEntryType.BlockStart, null, "Одиночное дефиле", 0, null),
        new(ScheduleEntryType.Event, 2, "Хацунэ Мику — Vocaloid", 180, "Одиночное дефиле"),
        new(ScheduleEntryType.Event, 3, "Эдвард Элрик — Стальной алхимик", 180, "Одиночное дефиле"),
        new(ScheduleEntryType.Event, 4, "Сейлор Мун — Сейлор Мун", 180, "Одиночное дефиле"),
        new(
            ScheduleEntryType.Event,
            5,
            "Тандзиро Камадо — Клинок, рассекающий демонов",
            180,
            "Одиночное дефиле"
        ),
        new(ScheduleEntryType.BlockStart, null, "Перерыв", 0, null),
        new(ScheduleEntryType.Event, 6, "Перерыв", 600, null),
        new(ScheduleEntryType.BlockStart, null, "Групповое дефиле", 0, null),
        new(ScheduleEntryType.Event, 7, "Команда 7 — Наруто", 300, "Групповое дефиле"),
        new(ScheduleEntryType.Event, 8, "Отряд разведки — Атака титанов", 300, "Групповое дефиле"),
        new(
            ScheduleEntryType.Event,
            9,
            "Класс 1-А — Моя геройская академия",
            300,
            "Групповое дефиле"
        ),
        new(ScheduleEntryType.BlockStart, null, "Концертная программа", 0, null),
        new(ScheduleEntryType.Event, 10, "Караоке-баттл", 1200, "Караоке"),
        new(ScheduleEntryType.BlockStart, null, "Закрытие", 0, null),
        new(ScheduleEntryType.Event, 11, "Награждение и закрытие", 1200, null),
    ];

    private static async Task<int> RunDemoSeedAsync(
        IServiceProvider services,
        TextWriter stdout,
        CancellationToken cancellationToken
    )
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await SeedDemoScheduleAsync(db, stdout, cancellationToken);
        var now = clock.GetUtcNow();
        await SeedDemoVotingAsync(db, now, cancellationToken);
        await EnableDemoVotingAsync(db, now, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        stdout.WriteLine("Demo data seeded");
        return 0;
    }

    private static async Task SeedDemoScheduleAsync(
        FanFanDbContext db,
        TextWriter stdout,
        CancellationToken cancellationToken
    )
    {
        if (await db.ScheduleEntries.AnyAsync(cancellationToken))
        {
            stdout.WriteLine("Schedule already has events, skipping demo programme");
            return;
        }

        for (var i = 0; i < DemoSchedule.Count; i++)
        {
            var row = DemoSchedule[i];
            db.ScheduleEntries.Add(
                new ScheduleEntryEntity
                {
                    Type = row.Type,
                    SortOrder = i + 1,
                    Number = row.Number,
                    Title = row.Title,
                    DurationSeconds = row.DurationSeconds,
                    NominationTitle = row.NominationTitle,
                }
            );
        }
    }

    private static async Task SeedDemoVotingAsync(
        FanFanDbContext db,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        for (var nomIndex = 0; nomIndex < DemoNominations.Count; nomIndex++)
        {
            var demo = DemoNominations[nomIndex];
            var cosplay2Id = DemoNominationIdBase + nomIndex;
            var nomination = await db.Nominations.SingleOrDefaultAsync(
                n => n.Cosplay2Id == cosplay2Id,
                cancellationToken
            );
            if (nomination is null)
            {
                nomination = new NominationEntity
                {
                    Cosplay2Id = cosplay2Id,
                    Code = demo.Code,
                    Title = demo.Title,
                    IsVotable = true,
                    UpdatedAt = now,
                };
                db.Nominations.Add(nomination);
            }
            else
            {
                nomination.Code = demo.Code;
                nomination.Title = demo.Title;
                nomination.IsVotable = true;
                nomination.UpdatedAt = now;
            }

            await SeedDemoParticipantsAsync(db, nomination, demo, nomIndex, now, cancellationToken);
        }
    }

    private static async Task SeedDemoParticipantsAsync(
        FanFanDbContext db,
        NominationEntity nomination,
        DemoNomination demo,
        int nominationIndex,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        for (var partIndex = 0; partIndex < demo.Participants.Count; partIndex++)
        {
            var item = demo.Participants[partIndex];
            var cosplay2Id = DemoParticipantIdBase + (nominationIndex * 100) + partIndex;
            var participant = await db.Participants.SingleOrDefaultAsync(
                p => p.Cosplay2Id == cosplay2Id,
                cancellationToken
            );
            if (participant is null)
            {
                db.Participants.Add(
                    new ParticipantEntity
                    {
                        Cosplay2Id = cosplay2Id,
                        Title = item.Title,
                        NominationId = nomination.Id,
                        VotingNumber = item.VotingNumber,
                        UpdatedAt = now,
                    }
                );
            }
            else
            {
                participant.Title = item.Title;
                participant.NominationId = nomination.Id;
                participant.VotingNumber = item.VotingNumber;
                participant.UpdatedAt = now;
            }
        }
    }

    private static async Task EnableDemoVotingAsync(
        FanFanDbContext db,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        var settings = await db.FestivalSettings.SingleAsync(
            s => s.Id == FestivalSettingsEntity.SingletonId,
            cancellationToken
        );
        settings.VotingStartsAt = now;
        settings.VotingEndsAt = now.AddDays(1);
        settings.UpdatedAt = now;
    }
}
