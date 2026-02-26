using System.Text;
using TicketPro.Api.Authorization;
using TicketPro.Api.Models;

namespace TicketPro.Api.Services;

public sealed class CityEventsService
{
    private readonly object _lock = new();

    private readonly List<CityEvent> _events;
    private readonly List<ParticipantRegistration> _registrations = [];
    private readonly List<UserAccount> _users;
    private readonly Dictionary<string, UserNotificationSettings> _notificationSettingsByEmail = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<UserNotification> _notifications = [];
    private readonly Dictionary<string, HashSet<int>> _favoritesByUser = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>> _subscriptionsByUser = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Venue> _venues;
    private readonly List<VenueProposal> _venueProposals = [];
    private readonly List<EventComment> _comments = [];
    private readonly List<EventReview> _reviews = [];
    private readonly List<ContentReport> _reports = [];
    private readonly List<AuditLogEntry> _auditLog = [];

    private readonly HashSet<string> _categories = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _districts = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _tags = new(StringComparer.OrdinalIgnoreCase);

    private SystemSettingsModel _systemSettings = new();

    private int _nextEventId;
    private int _nextRegistrationId = 1;
    private int _nextVenueId;
    private int _nextVenueProposalId = 1;
    private int _nextCommentId = 1;
    private int _nextReviewId = 1;
    private int _nextReportId = 1;
    private int _nextNotificationId = 1;
    private int _nextAuditId = 1;
    private int _nextUserId;

    public CityEventsService()
    {
        _venues = SeedVenues();
        _events = SeedEvents();
        _users = SeedUsers();
        SeedReports();
        IndexDirectories();

        _nextEventId = _events.Max(x => x.Id) + 1;
        _nextVenueId = _venues.Max(x => x.Id) + 1;
        _nextUserId = _users.Max(x => x.Id) + 1;

        foreach (var user in _users)
        {
            _notificationSettingsByEmail[user.Email] = new UserNotificationSettings();
        }

        AddAudit("system@citypulse.local", AppRole.Admin, "SeedData", "System", 0, "Инициализированы демо-данные платформы.");
    }

    public AuthResult RegisterAccount(RegisterUserFormModel form)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(form.Email);
            if (string.IsNullOrWhiteSpace(email))
            {
                return new AuthResult(false, "Укажите корректный email.", null);
            }

            if (_users.Any(x => x.Email.Equals(email, StringComparison.OrdinalIgnoreCase)))
            {
                return new AuthResult(false, "Пользователь с таким email уже существует.", null);
            }

            var role = form.RequestedRole switch
            {
                AppRole.Organizer => AppRole.Organizer,
                _ => AppRole.User
            };

            var account = new UserAccount
            {
                Id = _nextUserId++,
                Name = form.Name.Trim(),
                Email = email,
                Password = form.Password,
                Role = role,
                CreatedAtUtc = DateTime.UtcNow
            };

            _users.Add(account);
            _notificationSettingsByEmail[email] = new UserNotificationSettings();

            AddAudit(account.Email, account.Role, "Register", "UserAccount", account.Id, "Регистрация нового пользователя.");
            return new AuthResult(true, "Регистрация выполнена.", account);
        }
    }

    public AuthResult Login(LoginFormModel form)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(form.Email);
            var user = _users.FirstOrDefault(x => x.Email.Equals(email, StringComparison.OrdinalIgnoreCase));
            if (user is null || user.Password != form.Password)
            {
                return new AuthResult(false, "Неверный email или пароль.", null);
            }

            if (user.IsBlocked)
            {
                if (user.BlockedUntilUtc is not null && user.BlockedUntilUtc <= DateTime.UtcNow)
                {
                    user.IsBlocked = false;
                    user.BlockedUntilUtc = null;
                    user.BlockReason = string.Empty;
                }
                else
                {
                    var until = user.BlockedUntilUtc?.ToString("yyyy-MM-dd HH:mm") ?? "бессрочно";
                    return new AuthResult(false, $"Аккаунт заблокирован до {until}. Причина: {user.BlockReason}", null);
                }
            }

            AddAudit(user.Email, user.Role, "Login", "UserAccount", user.Id, "Вход в систему.");
            return new AuthResult(true, "Вход выполнен.", user);
        }
    }

    public UserAccount? GetUserByEmail(string? email)
    {
        lock (_lock)
        {
            var normalized = NormalizeEmail(email);
            return _users.FirstOrDefault(x => x.Email.Equals(normalized, StringComparison.OrdinalIgnoreCase));
        }
    }

    public IReadOnlyList<UserAccount> GetUsers()
    {
        lock (_lock)
        {
            return _users
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToList();
        }
    }

    public OperationResult AssignRole(string adminEmail, string targetEmail, AppRole role)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав для назначения ролей.");
            }

            var target = _users.FirstOrDefault(x => x.Email.Equals(NormalizeEmail(targetEmail), StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                return OperationResult.Fail("Пользователь не найден.");
            }

            target.Role = role;
            AddAudit(adminEmail, AppRole.Admin, "AssignRole", "UserAccount", target.Id, $"Назначена роль: {role}");
            return OperationResult.Ok("Роль пользователя обновлена.");
        }
    }

    public OperationResult BlockUser(string adminEmail, string targetEmail, int blockDays, string reason)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав для блокировки.");
            }

            var target = _users.FirstOrDefault(x => x.Email.Equals(NormalizeEmail(targetEmail), StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                return OperationResult.Fail("Пользователь не найден.");
            }

            target.IsBlocked = true;
            target.BlockReason = string.IsNullOrWhiteSpace(reason) ? "Нарушение правил платформы" : reason.Trim();
            target.BlockedUntilUtc = blockDays <= 0 ? null : DateTime.UtcNow.AddDays(blockDays);

            AddAudit(adminEmail, AppRole.Admin, "BlockUser", "UserAccount", target.Id, target.BlockReason);
            return OperationResult.Ok("Пользователь заблокирован.");
        }
    }

    public OperationResult UnblockUser(string adminEmail, string targetEmail)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав для разблокировки.");
            }

            var target = _users.FirstOrDefault(x => x.Email.Equals(NormalizeEmail(targetEmail), StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                return OperationResult.Fail("Пользователь не найден.");
            }

            target.IsBlocked = false;
            target.BlockedUntilUtc = null;
            target.BlockReason = string.Empty;

            AddAudit(adminEmail, AppRole.Admin, "UnblockUser", "UserAccount", target.Id, "Разблокировка пользователя.");
            return OperationResult.Ok("Пользователь разблокирован.");
        }
    }

    public IReadOnlyList<string> GetAllCategories()
    {
        lock (_lock)
        {
            return _categories.OrderBy(x => x).ToList();
        }
    }

    public IReadOnlyList<string> GetAllTags()
    {
        lock (_lock)
        {
            return _tags.OrderBy(x => x).ToList();
        }
    }

    public IReadOnlyList<string> GetAllDistricts()
    {
        lock (_lock)
        {
            return _districts.OrderBy(x => x).ToList();
        }
    }

    public IReadOnlyList<Venue> GetVenues(bool includeHidden, AppRole role)
    {
        lock (_lock)
        {
            var query = _venues.AsEnumerable();
            if (!includeHidden || role != AppRole.Admin)
            {
                query = query.Where(x => x.IsPublic);
            }

            return query
                .OrderBy(x => x.District)
                .ThenBy(x => x.Name)
                .ToList();
        }
    }

    public IReadOnlyList<VenueProposal> GetVenueProposals(VenueProposalStatus? status = null)
    {
        lock (_lock)
        {
            var query = _venueProposals.AsEnumerable();
            if (status.HasValue)
            {
                query = query.Where(x => x.Status == status.Value);
            }

            return query
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToList();
        }
    }

    public OperationResult AddVenue(string adminEmail, Venue venue)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Только администратор может добавлять площадки.");
            }

            venue.Id = _nextVenueId++;
            _venues.Add(venue);
            _districts.Add(venue.District);

            AddAudit(adminEmail, AppRole.Admin, "AddVenue", "Venue", venue.Id, venue.Name);
            return OperationResult.Ok("Площадка добавлена.");
        }
    }

    public OperationResult ToggleVenueVisibility(string adminEmail, int venueId)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав для управления площадками.");
            }

            var venue = _venues.FirstOrDefault(x => x.Id == venueId);
            if (venue is null)
            {
                return OperationResult.Fail("Площадка не найдена.");
            }

            venue.IsPublic = !venue.IsPublic;
            AddAudit(adminEmail, AppRole.Admin, "ToggleVenueVisibility", "Venue", venue.Id, $"Public={venue.IsPublic}");
            return OperationResult.Ok(venue.IsPublic ? "Площадка опубликована." : "Площадка скрыта.");
        }
    }

    public OperationResult ProposeVenue(VenueProposal proposal, string proposerEmail)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(proposerEmail);
            if (string.IsNullOrWhiteSpace(email))
            {
                return OperationResult.Fail("Требуется авторизация.");
            }

            proposal.Id = _nextVenueProposalId++;
            proposal.ProposedByEmail = email;
            proposal.Status = VenueProposalStatus.Pending;
            proposal.CreatedAtUtc = DateTime.UtcNow;
            _venueProposals.Add(proposal);

            AddAudit(email, GetRoleByEmail(email), "ProposeVenue", "VenueProposal", proposal.Id, proposal.Name);
            return OperationResult.Ok("Предложение площадки отправлено на модерацию.");
        }
    }

    public OperationResult ApproveVenueProposal(string adminEmail, int proposalId, string note)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var proposal = _venueProposals.FirstOrDefault(x => x.Id == proposalId);
            if (proposal is null)
            {
                return OperationResult.Fail("Предложение не найдено.");
            }

            if (proposal.Status != VenueProposalStatus.Pending)
            {
                return OperationResult.Fail("Это предложение уже обработано.");
            }

            proposal.Status = VenueProposalStatus.Approved;
            proposal.ModerationNote = note.Trim();

            var venue = new Venue
            {
                Id = _nextVenueId++,
                Name = proposal.Name,
                Address = proposal.Address,
                District = proposal.District,
                Description = "Площадка предложена организатором",
                Capacity = proposal.Capacity,
                IsAccessible = proposal.IsAccessible,
                IsPublic = true,
                Latitude = proposal.Latitude,
                Longitude = proposal.Longitude
            };

            _venues.Add(venue);
            _districts.Add(venue.District);

            AddAudit(adminEmail, AppRole.Admin, "ApproveVenueProposal", "VenueProposal", proposal.Id, proposal.Name);
            return OperationResult.Ok("Предложение одобрено, площадка добавлена в справочник.");
        }
    }

    public OperationResult RejectVenueProposal(string adminEmail, int proposalId, string note)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var proposal = _venueProposals.FirstOrDefault(x => x.Id == proposalId);
            if (proposal is null)
            {
                return OperationResult.Fail("Предложение не найдено.");
            }

            if (proposal.Status != VenueProposalStatus.Pending)
            {
                return OperationResult.Fail("Это предложение уже обработано.");
            }

            proposal.Status = VenueProposalStatus.Rejected;
            proposal.ModerationNote = note.Trim();

            AddAudit(adminEmail, AppRole.Admin, "RejectVenueProposal", "VenueProposal", proposal.Id, proposal.Name);
            return OperationResult.Ok("Предложение отклонено.");
        }
    }

    public OperationResult AddCategory(string adminEmail, string category)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var value = category.Trim();
            if (string.IsNullOrWhiteSpace(value))
            {
                return OperationResult.Fail("Категория не может быть пустой.");
            }

            _categories.Add(value);
            AddAudit(adminEmail, AppRole.Admin, "AddCategory", "Directory", 0, value);
            return OperationResult.Ok("Категория добавлена.");
        }
    }

    public OperationResult AddTag(string adminEmail, string tag)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var value = tag.Trim();
            if (string.IsNullOrWhiteSpace(value))
            {
                return OperationResult.Fail("Тег не может быть пустым.");
            }

            _tags.Add(value);
            AddAudit(adminEmail, AppRole.Admin, "AddTag", "Directory", 0, value);
            return OperationResult.Ok("Тег добавлен.");
        }
    }

    public OperationResult AddDistrict(string adminEmail, string district)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var value = district.Trim();
            if (string.IsNullOrWhiteSpace(value))
            {
                return OperationResult.Fail("Район не может быть пустым.");
            }

            _districts.Add(value);
            AddAudit(adminEmail, AppRole.Admin, "AddDistrict", "Directory", 0, value);
            return OperationResult.Ok("Район добавлен.");
        }
    }

    public IReadOnlyList<CityEvent> GetCatalogEvents(CatalogFilterModel filter, AppRole role, string? actorEmail)
    {
        lock (_lock)
        {
            var normalizedEmail = NormalizeEmail(actorEmail);
            IEnumerable<CityEvent> query = _events;

            query = role switch
            {
                AppRole.Admin => query,
                AppRole.Organizer => query.Where(x =>
                    x.Status == EventStatus.Published ||
                    x.OrganizerEmail.Equals(normalizedEmail, StringComparison.OrdinalIgnoreCase)),
                _ => query.Where(x => x.Status == EventStatus.Published)
            };

            if (!string.IsNullOrWhiteSpace(filter.Search))
            {
                var search = filter.Search.Trim();
                query = query.Where(x =>
                    x.Title.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    x.ShortDescription.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    x.FullDescription.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    x.Place.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    x.OrganizerName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    x.Tags.Any(tag => tag.Contains(search, StringComparison.OrdinalIgnoreCase)));
            }

            if (filter.DateFrom.HasValue)
            {
                var from = DateOnly.FromDateTime(filter.DateFrom.Value);
                query = query.Where(x => x.Date >= from);
            }

            if (filter.DateTo.HasValue)
            {
                var to = DateOnly.FromDateTime(filter.DateTo.Value);
                query = query.Where(x => x.Date <= to);
            }

            if (!string.Equals(filter.Category, "Все", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(x => x.Category.Equals(filter.Category, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.Equals(filter.Tag, "Все", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(x => x.Tags.Any(tag => tag.Equals(filter.Tag, StringComparison.OrdinalIgnoreCase)));
            }

            if (!string.Equals(filter.District, "Все", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(x => x.District.Equals(filter.District, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.Equals(filter.Format, "Все", StringComparison.OrdinalIgnoreCase) &&
                Enum.TryParse<EventFormat>(filter.Format, true, out var parsedFormat))
            {
                query = query.Where(x => x.Format == parsedFormat);
            }

            query = filter.PriceFilter switch
            {
                PriceFilterMode.Free => query.Where(x => x.Price <= 0),
                PriceFilterMode.Paid => query.Where(x => x.Price > 0),
                _ => query
            };

            if (!string.Equals(filter.AgeRestriction, "Все", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(x => x.AgeRestriction.Equals(filter.AgeRestriction, StringComparison.OrdinalIgnoreCase));
            }

            if (filter.OnlyWithSeats)
            {
                query = query.Where(x => GetAvailableSeatsUnsafe(x.Id) > 0);
            }

            if (filter.OnlyAccessible)
            {
                query = query.Where(x =>
                    !x.AccessibilityLabel.Contains("нет", StringComparison.OrdinalIgnoreCase) &&
                    !x.AccessibilityLabel.Contains("огранич", StringComparison.OrdinalIgnoreCase));
            }

            return query
                .OrderBy(x => x.Date)
                .ThenBy(x => x.Time)
                .ToList();
        }
    }

    public IReadOnlyList<MapClusterInfo> GetMapClusters(CatalogFilterModel filter, AppRole role, string? actorEmail)
    {
        lock (_lock)
        {
            return GetCatalogEvents(filter, role, actorEmail)
                .GroupBy(x => x.District)
                .Select(g => new MapClusterInfo
                {
                    District = g.Key,
                    EventCount = g.Count()
                })
                .OrderByDescending(x => x.EventCount)
                .ToList();
        }
    }

    public IReadOnlyList<CityEvent> GetNearbyEvents(double latitude, double longitude, double radiusKm, CatalogFilterModel filter, AppRole role, string? actorEmail)
    {
        lock (_lock)
        {
            var all = GetCatalogEvents(filter, role, actorEmail);
            return all
                .Where(x => DistanceKm(latitude, longitude, x.Latitude, x.Longitude) <= radiusKm)
                .OrderBy(x => DistanceKm(latitude, longitude, x.Latitude, x.Longitude))
                .ToList();
        }
    }

    public IReadOnlyList<CityEvent> GetEventsForOrganizer(string? organizerEmail)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(organizerEmail);
            return _events
                .Where(x => x.OrganizerEmail.Equals(email, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.Date)
                .ThenBy(x => x.Title)
                .ToList();
        }
    }

    public IReadOnlyList<CityEvent> GetModerationQueue()
    {
        lock (_lock)
        {
            return _events
                .Where(x => x.Status == EventStatus.SubmittedForReview)
                .OrderBy(x => x.Date)
                .ToList();
        }
    }

    public int GetAvailableSeats(int eventId)
    {
        lock (_lock)
        {
            return GetAvailableSeatsUnsafe(eventId);
        }
    }

    public OperationResult CreateEventDraft(OrganizerEventDraftFormModel form, string? organizerEmail, string organizerName)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(organizerEmail);
            if (string.IsNullOrWhiteSpace(email))
            {
                return OperationResult.Fail("Только авторизованный организатор может создавать событие.");
            }

            if (!TimeOnly.TryParse(form.Time, out var parsedTime))
            {
                return OperationResult.Fail("Неверный формат времени. Используйте HH:mm.");
            }

            if (form.RegistrationDeadline > form.Date)
            {
                return OperationResult.Fail("Дедлайн регистрации не может быть позже даты события.");
            }

            if (!form.IsFree && form.Price <= 0)
            {
                return OperationResult.Fail("Для платного события цена должна быть больше 0.");
            }

            if (IsVenueBusy(form.Place, form.Date, parsedTime.ToString("HH:mm")))
            {
                return OperationResult.Fail("Внимание: площадка занята в выбранный слот. Измените дату/время или площадку.");
            }

            var cityEvent = new CityEvent
            {
                Id = _nextEventId++,
                Title = form.Title.Trim(),
                ShortDescription = form.ShortDescription.Trim(),
                FullDescription = form.FullDescription.Trim(),
                Category = form.Category.Trim(),
                Tags = ParseTags(form.TagsCsv),
                District = form.District.Trim(),
                Format = form.Format,
                AgeRestriction = form.AgeRestriction.Trim(),
                AccessibilityLabel = form.AccessibilityLabel.Trim(),
                Date = form.Date,
                Time = parsedTime.ToString("HH:mm"),
                Place = form.Place.Trim(),
                Latitude = form.Latitude,
                Longitude = form.Longitude,
                Capacity = form.Capacity,
                RegistrationLimitPerUser = form.RegistrationLimitPerUser,
                RegistrationDeadline = form.RegistrationDeadline,
                Price = form.IsFree ? 0 : form.Price,
                OrganizerEmail = email,
                OrganizerName = organizerName,
                Status = EventStatus.Draft,
                IsRecurring = form.IsRecurring,
                RecurrenceRule = form.RecurrenceRule.Trim(),
                ContactInfo = form.ContactInfo.Trim(),
                ExternalLink = form.ExternalLink.Trim(),
                CoverImageUrl = form.CoverImageUrl.Trim(),
                AllowComments = form.AllowComments,
                AllowReviews = form.AllowReviews,
                AllowGroupRegistration = form.AllowGroupRegistration,
                RequiresApproval = form.RequiresApproval,
                WaitlistEnabled = form.WaitlistEnabled,
                ParticipationRules = form.ParticipationRules.Trim(),
                CancellationPolicy = form.CancellationPolicy.Trim(),
                DataPolicy = form.DataPolicy.Trim(),
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow,
                Sessions =
                [
                    new EventSession
                    {
                        Id = 1,
                        Date = form.Date,
                        StartTime = parsedTime.ToString("HH:mm"),
                        EndTime = parsedTime.AddHours(2).ToString("HH:mm")
                    }
                ]
            };

            _events.Add(cityEvent);
            IndexDirectoriesForEvent(cityEvent);

            AddAudit(email, GetRoleByEmail(email), "CreateEventDraft", "CityEvent", cityEvent.Id, cityEvent.Title);
            return OperationResult.Ok("Черновик события создан.");
        }
    }

    public OperationResult CloneEvent(int eventId, string? organizerEmail)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(organizerEmail);
            var source = _events.FirstOrDefault(x => x.Id == eventId);
            if (source is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!CanManageEvent(email, source))
            {
                return OperationResult.Fail("Можно клонировать только свои события (или вы должны быть админом).");
            }

            var clone = new CityEvent
            {
                Id = _nextEventId++,
                Title = $"{source.Title} (копия)",
                ShortDescription = source.ShortDescription,
                FullDescription = source.FullDescription,
                Category = source.Category,
                Tags = [.. source.Tags],
                District = source.District,
                Format = source.Format,
                AgeRestriction = source.AgeRestriction,
                AccessibilityLabel = source.AccessibilityLabel,
                Date = source.Date.AddDays(7),
                Time = source.Time,
                Place = source.Place,
                Latitude = source.Latitude,
                Longitude = source.Longitude,
                Capacity = source.Capacity,
                RegistrationLimitPerUser = source.RegistrationLimitPerUser,
                RegistrationDeadline = source.RegistrationDeadline.AddDays(7),
                Price = source.Price,
                OrganizerEmail = source.OrganizerEmail,
                OrganizerName = source.OrganizerName,
                Status = EventStatus.Draft,
                IsRecurring = source.IsRecurring,
                RecurrenceRule = source.RecurrenceRule,
                ContactInfo = source.ContactInfo,
                ExternalLink = source.ExternalLink,
                CoverImageUrl = source.CoverImageUrl,
                GalleryImageUrls = [.. source.GalleryImageUrls],
                AllowComments = source.AllowComments,
                AllowReviews = source.AllowReviews,
                AllowGroupRegistration = source.AllowGroupRegistration,
                RequiresApproval = source.RequiresApproval,
                WaitlistEnabled = source.WaitlistEnabled,
                ParticipationRules = source.ParticipationRules,
                CancellationPolicy = source.CancellationPolicy,
                DataPolicy = source.DataPolicy,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow,
                Sessions = source.Sessions
                    .Select((session, idx) => new EventSession
                    {
                        Id = idx + 1,
                        Date = session.Date.AddDays(7),
                        StartTime = session.StartTime,
                        EndTime = session.EndTime
                    })
                    .ToList()
            };

            _events.Add(clone);
            AddAudit(email, GetRoleByEmail(email), "CloneEvent", "CityEvent", clone.Id, clone.Title);
            return OperationResult.Ok("Копия события создана как черновик.");
        }
    }

    public OperationResult SubmitEventForModeration(int eventId, string? organizerEmail)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(organizerEmail);
            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!CanManageEvent(email, cityEvent))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            if (cityEvent.Status is not EventStatus.Draft and not EventStatus.Rejected)
            {
                return OperationResult.Fail("На модерацию можно отправить только черновик или отклоненное событие.");
            }

            cityEvent.Status = EventStatus.SubmittedForReview;
            cityEvent.ModerationNote = string.Empty;
            cityEvent.UpdatedAtUtc = DateTime.UtcNow;

            AddAudit(email, GetRoleByEmail(email), "SubmitEventForModeration", "CityEvent", cityEvent.Id, cityEvent.Title);
            return OperationResult.Ok("Событие отправлено на модерацию.");
        }
    }

    public OperationResult CancelEventByOrganizer(int eventId, string? organizerEmail)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(organizerEmail);
            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!CanManageEvent(email, cityEvent))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            if (cityEvent.Status is EventStatus.Completed or EventStatus.Archived)
            {
                return OperationResult.Fail("Завершенное или архивное событие отменить нельзя.");
            }

            cityEvent.Status = EventStatus.Cancelled;
            cityEvent.ModerationNote = "Отменено организатором.";
            cityEvent.UpdatedAtUtc = DateTime.UtcNow;

            NotifyParticipantsForEvent(cityEvent.Id, NotificationChannel.InApp, "Событие отменено", _systemSettings.EventCancelledTemplate);
            AddAudit(email, GetRoleByEmail(email), "CancelEvent", "CityEvent", cityEvent.Id, cityEvent.Title);
            return OperationResult.Ok("Событие отменено.");
        }
    }

    public OperationResult RescheduleEvent(int eventId, string actorEmail, DateOnly newDate, string newTime, string reason)
    {
        lock (_lock)
        {
            if (!TimeOnly.TryParse(newTime, out _))
            {
                return OperationResult.Fail("Неверный формат времени. Используйте HH:mm.");
            }

            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!CanManageEvent(actorEmail, cityEvent))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            cityEvent.Date = newDate;
            cityEvent.Time = newTime;
            cityEvent.Status = EventStatus.Rescheduled;
            cityEvent.ModerationNote = reason.Trim();
            cityEvent.UpdatedAtUtc = DateTime.UtcNow;

            NotifyParticipantsForEvent(cityEvent.Id, NotificationChannel.InApp, "Событие перенесено", _systemSettings.EventRescheduledTemplate);
            AddAudit(actorEmail, GetRoleByEmail(actorEmail), "RescheduleEvent", "CityEvent", cityEvent.Id, reason);
            return OperationResult.Ok("Событие перенесено.");
        }
    }

    public OperationResult CompleteEvent(int eventId, string actorEmail)
    {
        lock (_lock)
        {
            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!CanManageEvent(actorEmail, cityEvent))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            cityEvent.Status = EventStatus.Completed;
            cityEvent.UpdatedAtUtc = DateTime.UtcNow;

            foreach (var reg in _registrations.Where(x => x.EventId == eventId && x.Status == RegistrationStatus.Confirmed))
            {
                reg.Status = RegistrationStatus.Attended;
                reg.IsCheckedIn = true;
                reg.UpdatedAtUtc = DateTime.UtcNow;
            }

            AddAudit(actorEmail, GetRoleByEmail(actorEmail), "CompleteEvent", "CityEvent", cityEvent.Id, cityEvent.Title);
            return OperationResult.Ok("Событие переведено в завершенные.");
        }
    }

    public OperationResult ArchiveEvent(int eventId, string actorEmail)
    {
        lock (_lock)
        {
            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!CanManageEvent(actorEmail, cityEvent))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            cityEvent.Status = EventStatus.Archived;
            cityEvent.UpdatedAtUtc = DateTime.UtcNow;

            AddAudit(actorEmail, GetRoleByEmail(actorEmail), "ArchiveEvent", "CityEvent", cityEvent.Id, cityEvent.Title);
            return OperationResult.Ok("Событие архивировано.");
        }
    }

    public OperationResult ApproveEvent(int eventId, string adminNote, string adminEmail)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (cityEvent.Status != EventStatus.SubmittedForReview)
            {
                return OperationResult.Fail("Это событие не находится в очереди модерации.");
            }

            cityEvent.Status = EventStatus.Published;
            cityEvent.ModerationNote = string.IsNullOrWhiteSpace(adminNote)
                ? "Одобрено администратором."
                : adminNote.Trim();
            cityEvent.UpdatedAtUtc = DateTime.UtcNow;

            PushNotification(cityEvent.OrganizerEmail, NotificationChannel.InApp, "Событие одобрено", _systemSettings.EventApprovedTemplate);
            AddAudit(adminEmail, AppRole.Admin, "ApproveEvent", "CityEvent", cityEvent.Id, cityEvent.Title);
            return OperationResult.Ok("Событие опубликовано.");
        }
    }

    public OperationResult RejectEvent(int eventId, string adminNote, string adminEmail)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (cityEvent.Status != EventStatus.SubmittedForReview)
            {
                return OperationResult.Fail("Это событие не находится в очереди модерации.");
            }

            cityEvent.Status = EventStatus.Rejected;
            cityEvent.ModerationNote = string.IsNullOrWhiteSpace(adminNote)
                ? "Отклонено администратором без комментария."
                : adminNote.Trim();
            cityEvent.UpdatedAtUtc = DateTime.UtcNow;

            PushNotification(cityEvent.OrganizerEmail, NotificationChannel.InApp, "Событие отклонено", _systemSettings.EventRejectedTemplate);
            AddAudit(adminEmail, AppRole.Admin, "RejectEvent", "CityEvent", cityEvent.Id, cityEvent.Title);
            return OperationResult.Ok("Событие отклонено.");
        }
    }

    public OperationResult RegisterForEvent(RegistrationFormModel form)
    {
        lock (_lock)
        {
            if (form.EventId is null)
            {
                return OperationResult.Fail("Выберите событие.");
            }

            if (!form.ConsentAccepted)
            {
                return OperationResult.Fail("Необходимо согласие на обработку данных.");
            }

            var email = NormalizeEmail(form.Email);
            var user = _users.FirstOrDefault(x => x.Email.Equals(email, StringComparison.OrdinalIgnoreCase));
            if (user is null)
            {
                return OperationResult.Fail("Для регистрации на событие требуется аккаунт.");
            }

            if (user.IsBlocked)
            {
                return OperationResult.Fail("Аккаунт заблокирован, регистрация недоступна.");
            }

            var cityEvent = _events.FirstOrDefault(x => x.Id == form.EventId.Value);
            if (cityEvent is null || cityEvent.Status != EventStatus.Published)
            {
                return OperationResult.Fail("Регистрация доступна только на опубликованные события.");
            }

            if (DateOnly.FromDateTime(DateTime.UtcNow) > cityEvent.RegistrationDeadline)
            {
                return OperationResult.Fail("Срок регистрации на это событие истек.");
            }

            if (form.GroupSize > 1 && !cityEvent.AllowGroupRegistration)
            {
                return OperationResult.Fail("Групповая регистрация на это событие отключена.");
            }

            var alreadyBooked = _registrations
                .Where(x => x.EventId == cityEvent.Id && x.Email.Equals(email, StringComparison.OrdinalIgnoreCase))
                .Where(x => x.Status is not RegistrationStatus.Cancelled and not RegistrationStatus.Rejected)
                .Sum(x => x.GroupSize);

            if (cityEvent.RegistrationLimitPerUser > 0 && alreadyBooked + form.GroupSize > cityEvent.RegistrationLimitPerUser)
            {
                return OperationResult.Fail($"Лимит на пользователя: {cityEvent.RegistrationLimitPerUser}.");
            }

            var availableSeats = GetAvailableSeatsUnsafe(cityEvent.Id);
            RegistrationStatus status;

            if (cityEvent.RequiresApproval)
            {
                status = RegistrationStatus.Created;
            }
            else if (availableSeats >= form.GroupSize)
            {
                status = RegistrationStatus.Confirmed;
            }
            else if (cityEvent.WaitlistEnabled)
            {
                status = RegistrationStatus.WaitingList;
            }
            else
            {
                return OperationResult.Fail("Свободных мест нет.");
            }

            var registration = new ParticipantRegistration
            {
                Id = _nextRegistrationId++,
                EventId = cityEvent.Id,
                EventTitle = cityEvent.Title,
                Name = form.Name.Trim(),
                Email = email,
                GroupSize = form.GroupSize,
                Status = status,
                IsCheckedIn = false,
                QrToken = Guid.NewGuid().ToString("N"),
                Answers =
                [
                    new RegistrationAnswer
                    {
                        Question = "Комментарий/пожелания участника",
                        Answer = form.CustomAnswer.Trim()
                    }
                ],
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };

            _registrations.Add(registration);

            var message = status switch
            {
                RegistrationStatus.WaitingList => "Мест нет: вы добавлены в лист ожидания.",
                RegistrationStatus.Created => "Заявка создана и ожидает подтверждения организатором.",
                _ => "Регистрация подтверждена. QR-билет сформирован."
            };

            PushNotification(email, NotificationChannel.InApp, "Статус регистрации", message);
            AddAudit(email, user.Role, "RegisterForEvent", "ParticipantRegistration", registration.Id, cityEvent.Title);

            return OperationResult.Ok(message);
        }
    }

    public IReadOnlyList<ParticipantRegistration> GetRegistrationsForUser(string? email)
    {
        lock (_lock)
        {
            var normalized = NormalizeEmail(email);
            return _registrations
                .Where(x => x.Email.Equals(normalized, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToList();
        }
    }

    public IReadOnlyList<ParticipantRegistration> GetRegistrationsForEvent(int eventId)
    {
        lock (_lock)
        {
            return _registrations
                .Where(x => x.EventId == eventId)
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToList();
        }
    }

    public OperationResult CancelMyRegistration(int registrationId, string? email)
    {
        lock (_lock)
        {
            var normalized = NormalizeEmail(email);
            var registration = _registrations.FirstOrDefault(x => x.Id == registrationId);
            if (registration is null)
            {
                return OperationResult.Fail("Регистрация не найдена.");
            }

            if (!registration.Email.Equals(normalized, StringComparison.OrdinalIgnoreCase))
            {
                return OperationResult.Fail("Можно отменить только собственную регистрацию.");
            }

            if (registration.Status is RegistrationStatus.Cancelled or RegistrationStatus.Attended)
            {
                return OperationResult.Fail("Эту регистрацию уже нельзя отменить.");
            }

            registration.Status = RegistrationStatus.Cancelled;
            registration.UpdatedAtUtc = DateTime.UtcNow;

            PromoteFromWaitlistUnsafe(registration.EventId);

            PushNotification(registration.Email, NotificationChannel.InApp, "Регистрация отменена", "Вы отменили участие в событии.");
            AddAudit(registration.Email, GetRoleByEmail(registration.Email), "CancelMyRegistration", "ParticipantRegistration", registration.Id, registration.EventTitle);
            return OperationResult.Ok("Регистрация отменена.");
        }
    }

    public OperationResult UpdateRegistrationStatusByOrganizer(int registrationId, string? actorEmail, RegistrationStatus status)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(actorEmail);
            var registration = _registrations.FirstOrDefault(x => x.Id == registrationId);
            if (registration is null)
            {
                return OperationResult.Fail("Регистрация не найдена.");
            }

            var cityEvent = _events.FirstOrDefault(x => x.Id == registration.EventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие регистрации не найдено.");
            }

            if (!CanManageEvent(email, cityEvent))
            {
                return OperationResult.Fail("Недостаточно прав для изменения статуса регистрации.");
            }

            if (status == RegistrationStatus.Confirmed)
            {
                var available = GetAvailableSeatsUnsafe(cityEvent.Id);
                if (available < registration.GroupSize)
                {
                    return OperationResult.Fail("Недостаточно мест для подтверждения.");
                }
            }

            registration.Status = status;
            registration.UpdatedAtUtc = DateTime.UtcNow;

            if (status == RegistrationStatus.Attended)
            {
                registration.IsCheckedIn = true;
            }

            if (status is RegistrationStatus.Cancelled or RegistrationStatus.Rejected)
            {
                PromoteFromWaitlistUnsafe(cityEvent.Id);
            }

            PushNotification(registration.Email, NotificationChannel.InApp, "Изменен статус регистрации", $"Новый статус: {status}");
            AddAudit(email, GetRoleByEmail(email), "UpdateRegistrationStatus", "ParticipantRegistration", registration.Id, status.ToString());

            return OperationResult.Ok("Статус регистрации обновлен.");
        }
    }

    public OperationResult CheckInParticipantByQr(string qrToken, string actorEmail)
    {
        lock (_lock)
        {
            var registration = _registrations.FirstOrDefault(x => x.QrToken.Equals(qrToken, StringComparison.OrdinalIgnoreCase));
            if (registration is null)
            {
                return OperationResult.Fail("QR-код не найден.");
            }

            return UpdateRegistrationStatusByOrganizer(registration.Id, actorEmail, RegistrationStatus.Attended);
        }
    }

    public OperationResult SendAnnouncementToParticipants(EventAnnouncementFormModel form, string organizerEmail)
    {
        lock (_lock)
        {
            if (form.EventId is null)
            {
                return OperationResult.Fail("Выберите событие.");
            }

            var cityEvent = _events.FirstOrDefault(x => x.Id == form.EventId.Value);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!CanManageEvent(organizerEmail, cityEvent))
            {
                return OperationResult.Fail("Недостаточно прав для рассылки.");
            }

            var recipients = _registrations
                .Where(x => x.EventId == cityEvent.Id)
                .Where(x => x.Status is RegistrationStatus.Confirmed or RegistrationStatus.Created or RegistrationStatus.WaitingList)
                .Select(x => x.Email)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var recipient in recipients)
            {
                PushNotification(recipient, NotificationChannel.InApp, form.Subject.Trim(), form.Message.Trim());
            }

            AddAudit(organizerEmail, GetRoleByEmail(organizerEmail), "SendAnnouncement", "CityEvent", cityEvent.Id, $"Recipients={recipients.Count}");
            return OperationResult.Ok($"Рассылка отправлена: {recipients.Count} участникам.");
        }
    }

    public IReadOnlyCollection<int> GetFavoriteEventIds(string? email)
    {
        lock (_lock)
        {
            var key = NormalizeEmail(email);
            if (!_favoritesByUser.TryGetValue(key, out var set))
            {
                return [];
            }

            return set.ToArray();
        }
    }

    public IReadOnlyList<CityEvent> GetFavoriteEvents(string? email)
    {
        lock (_lock)
        {
            var key = NormalizeEmail(email);
            if (!_favoritesByUser.TryGetValue(key, out var set))
            {
                return [];
            }

            return _events
                .Where(x => set.Contains(x.Id))
                .OrderBy(x => x.Date)
                .ToList();
        }
    }

    public void ToggleFavorite(string? email, int eventId)
    {
        lock (_lock)
        {
            var key = NormalizeEmail(email);
            if (string.IsNullOrWhiteSpace(key) || !_events.Any(x => x.Id == eventId))
            {
                return;
            }

            if (!_favoritesByUser.TryGetValue(key, out var set))
            {
                set = [];
                _favoritesByUser[key] = set;
            }

            if (!set.Add(eventId))
            {
                set.Remove(eventId);
            }

            AddAudit(key, GetRoleByEmail(key), "ToggleFavorite", "CityEvent", eventId, set.Contains(eventId) ? "Added" : "Removed");
        }
    }

    public IReadOnlyCollection<string> GetCategorySubscriptions(string? email)
    {
        lock (_lock)
        {
            var key = NormalizeEmail(email);
            if (!_subscriptionsByUser.TryGetValue(key, out var set))
            {
                return [];
            }

            return set.OrderBy(x => x).ToArray();
        }
    }

    public void ToggleCategorySubscription(string? email, string category)
    {
        lock (_lock)
        {
            var key = NormalizeEmail(email);
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(category))
            {
                return;
            }

            if (!_subscriptionsByUser.TryGetValue(key, out var set))
            {
                set = [];
                _subscriptionsByUser[key] = set;
            }

            if (!set.Add(category))
            {
                set.Remove(category);
            }

            AddAudit(key, GetRoleByEmail(key), "ToggleCategorySubscription", "Category", 0, category);
        }
    }

    public UserNotificationSettings GetNotificationSettings(string? email)
    {
        lock (_lock)
        {
            var key = NormalizeEmail(email);
            if (string.IsNullOrWhiteSpace(key))
            {
                return new UserNotificationSettings();
            }

            if (!_notificationSettingsByEmail.TryGetValue(key, out var settings))
            {
                settings = new UserNotificationSettings();
                _notificationSettingsByEmail[key] = settings;
            }

            return new UserNotificationSettings
            {
                EmailEnabled = settings.EmailEnabled,
                PushEnabled = settings.PushEnabled,
                TelegramEnabled = settings.TelegramEnabled,
                InAppEnabled = settings.InAppEnabled,
                ReminderHoursBefore = settings.ReminderHoursBefore,
                TelegramHandle = settings.TelegramHandle
            };
        }
    }

    public OperationResult SaveNotificationSettings(string? email, UserNotificationSettings settings)
    {
        lock (_lock)
        {
            var key = NormalizeEmail(email);
            if (string.IsNullOrWhiteSpace(key))
            {
                return OperationResult.Fail("Требуется авторизация.");
            }

            _notificationSettingsByEmail[key] = settings;
            AddAudit(key, GetRoleByEmail(key), "SaveNotificationSettings", "UserSettings", 0, "Обновлены каналы уведомлений.");
            return OperationResult.Ok("Настройки уведомлений сохранены.");
        }
    }

    public IReadOnlyList<UserNotification> GetNotificationsForUser(string? email)
    {
        lock (_lock)
        {
            var key = NormalizeEmail(email);
            return _notifications
                .Where(x => x.RecipientEmail.Equals(key, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToList();
        }
    }

    public void MarkNotificationRead(int notificationId, string? email)
    {
        lock (_lock)
        {
            var key = NormalizeEmail(email);
            var notification = _notifications
                .FirstOrDefault(x => x.Id == notificationId && x.RecipientEmail.Equals(key, StringComparison.OrdinalIgnoreCase));

            if (notification is null)
            {
                return;
            }

            notification.IsRead = true;
        }
    }

    public IReadOnlyList<EventComment> GetCommentsForEvent(int eventId, bool includeHidden)
    {
        lock (_lock)
        {
            var query = _comments.Where(x => x.EventId == eventId);
            if (!includeHidden)
            {
                query = query.Where(x => !x.IsHidden);
            }

            return query
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToList();
        }
    }

    public OperationResult AddComment(int eventId, string authorEmail, string authorName, string text)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(authorEmail);
            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!cityEvent.AllowComments)
            {
                return OperationResult.Fail("Комментарии для этого события отключены.");
            }

            if (string.IsNullOrWhiteSpace(email))
            {
                return OperationResult.Fail("Требуется авторизация.");
            }

            var today = DateTime.UtcNow;
            var commentsForLastHour = _comments
                .Count(x => x.AuthorEmail.Equals(email, StringComparison.OrdinalIgnoreCase) && x.CreatedAtUtc > today.AddHours(-1));

            if (commentsForLastHour >= _systemSettings.AntiSpamMaxCommentsPerHour)
            {
                return OperationResult.Fail("Превышен лимит комментариев за час.");
            }

            var comment = new EventComment
            {
                Id = _nextCommentId++,
                EventId = eventId,
                AuthorEmail = email,
                AuthorName = authorName,
                Text = text.Trim(),
                CreatedAtUtc = DateTime.UtcNow,
                IsHidden = false
            };

            _comments.Add(comment);
            AddAudit(email, GetRoleByEmail(email), "AddComment", "EventComment", comment.Id, cityEvent.Title);
            return OperationResult.Ok("Комментарий добавлен.");
        }
    }

    public IReadOnlyList<EventReview> GetReviewsForEvent(int eventId, bool includeHidden)
    {
        lock (_lock)
        {
            var query = _reviews.Where(x => x.EventId == eventId);
            if (!includeHidden)
            {
                query = query.Where(x => !x.IsHidden);
            }

            return query
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToList();
        }
    }

    public OperationResult AddReview(int eventId, string authorEmail, string authorName, int rating, string text)
    {
        lock (_lock)
        {
            if (rating is < 1 or > 5)
            {
                return OperationResult.Fail("Оценка должна быть от 1 до 5.");
            }

            var email = NormalizeEmail(authorEmail);
            if (string.IsNullOrWhiteSpace(email))
            {
                return OperationResult.Fail("Требуется авторизация.");
            }

            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!cityEvent.AllowReviews)
            {
                return OperationResult.Fail("Отзывы для этого события отключены.");
            }

            var canReview = _registrations.Any(x =>
                x.EventId == eventId &&
                x.Email.Equals(email, StringComparison.OrdinalIgnoreCase) &&
                x.Status is RegistrationStatus.Attended or RegistrationStatus.Confirmed) ||
                cityEvent.Status is EventStatus.Completed or EventStatus.Archived;

            if (!canReview)
            {
                return OperationResult.Fail("Оставить отзыв можно после участия в событии.");
            }

            var review = new EventReview
            {
                Id = _nextReviewId++,
                EventId = eventId,
                AuthorEmail = email,
                AuthorName = authorName,
                Rating = rating,
                Text = text.Trim(),
                IsHidden = false,
                CreatedAtUtc = DateTime.UtcNow
            };

            _reviews.Add(review);
            AddAudit(email, GetRoleByEmail(email), "AddReview", "EventReview", review.Id, cityEvent.Title);
            return OperationResult.Ok("Отзыв добавлен.");
        }
    }

    public OperationResult ModerateComment(int commentId, bool hide, string adminEmail)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var comment = _comments.FirstOrDefault(x => x.Id == commentId);
            if (comment is null)
            {
                return OperationResult.Fail("Комментарий не найден.");
            }

            comment.IsHidden = hide;
            AddAudit(adminEmail, AppRole.Admin, "ModerateComment", "EventComment", comment.Id, hide ? "Hidden" : "Shown");
            return OperationResult.Ok(hide ? "Комментарий скрыт." : "Комментарий опубликован.");
        }
    }

    public OperationResult ModerateReview(int reviewId, bool hide, string adminEmail)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var review = _reviews.FirstOrDefault(x => x.Id == reviewId);
            if (review is null)
            {
                return OperationResult.Fail("Отзыв не найден.");
            }

            review.IsHidden = hide;
            AddAudit(adminEmail, AppRole.Admin, "ModerateReview", "EventReview", review.Id, hide ? "Hidden" : "Shown");
            return OperationResult.Ok(hide ? "Отзыв скрыт." : "Отзыв опубликован.");
        }
    }

    public IReadOnlyList<ContentReport> GetReports(ReportStatus? status = null)
    {
        lock (_lock)
        {
            var query = _reports.AsEnumerable();
            if (status.HasValue)
            {
                query = query.Where(x => x.Status == status.Value);
            }

            return query
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToList();
        }
    }

    public OperationResult CreateReport(string reporterEmail, string targetType, int targetId, string reason)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(reporterEmail);
            if (string.IsNullOrWhiteSpace(email))
            {
                return OperationResult.Fail("Требуется авторизация.");
            }

            if (string.IsNullOrWhiteSpace(reason))
            {
                return OperationResult.Fail("Укажите причину жалобы.");
            }

            var report = new ContentReport
            {
                Id = _nextReportId++,
                ReporterEmail = email,
                TargetType = targetType.Trim(),
                TargetId = targetId,
                Reason = reason.Trim(),
                Status = ReportStatus.Open,
                CreatedAtUtc = DateTime.UtcNow
            };

            _reports.Add(report);
            AddAudit(email, GetRoleByEmail(email), "CreateReport", "ContentReport", report.Id, report.TargetType);
            return OperationResult.Ok("Жалоба отправлена администратору.");
        }
    }

    public OperationResult SetReportStatus(int reportId, ReportStatus status, string adminEmail, string note)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var report = _reports.FirstOrDefault(x => x.Id == reportId);
            if (report is null)
            {
                return OperationResult.Fail("Жалоба не найдена.");
            }

            report.Status = status;
            report.ResolutionNote = note.Trim();

            AddAudit(adminEmail, AppRole.Admin, "SetReportStatus", "ContentReport", report.Id, status.ToString());
            return OperationResult.Ok("Статус жалобы обновлен.");
        }
    }

    public DashboardMetrics GetDashboardMetrics()
    {
        lock (_lock)
        {
            return new DashboardMetrics
            {
                TotalEvents = _events.Count,
                PublishedEvents = _events.Count(x => x.Status == EventStatus.Published),
                DraftEvents = _events.Count(x => x.Status == EventStatus.Draft),
                PendingModerationEvents = _events.Count(x => x.Status == EventStatus.SubmittedForReview),
                TotalRegistrations = _registrations.Count,
                WaitingListRegistrations = _registrations.Count(x => x.Status == RegistrationStatus.WaitingList),
                TotalUsers = _users.Count,
                BlockedUsers = _users.Count(x => x.IsBlocked),
                OpenReports = _reports.Count(x => x.Status == ReportStatus.Open || x.Status == ReportStatus.InProgress),
                TotalVenues = _venues.Count
            };
        }
    }

    public SystemSettingsModel GetSystemSettings()
    {
        lock (_lock)
        {
            return new SystemSettingsModel
            {
                MaxFileUploadMb = _systemSettings.MaxFileUploadMb,
                AntiSpamMaxCommentsPerHour = _systemSettings.AntiSpamMaxCommentsPerHour,
                AllowScheduledPublishing = _systemSettings.AllowScheduledPublishing,
                EventApprovedTemplate = _systemSettings.EventApprovedTemplate,
                EventRejectedTemplate = _systemSettings.EventRejectedTemplate,
                EventRescheduledTemplate = _systemSettings.EventRescheduledTemplate,
                EventCancelledTemplate = _systemSettings.EventCancelledTemplate
            };
        }
    }

    public OperationResult UpdateSystemSettings(string adminEmail, SystemSettingsModel settings)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            _systemSettings = settings;
            AddAudit(adminEmail, AppRole.Admin, "UpdateSystemSettings", "SystemSettings", 0, "Системные настройки обновлены.");
            return OperationResult.Ok("Системные настройки сохранены.");
        }
    }

    public IReadOnlyList<AuditLogEntry> GetAuditLog(int limit = 200)
    {
        lock (_lock)
        {
            return _auditLog
                .OrderByDescending(x => x.CreatedAtUtc)
                .Take(limit)
                .ToList();
        }
    }

    public string BuildParticipantsCsv(int eventId, string actorEmail)
    {
        lock (_lock)
        {
            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null || !CanManageEvent(actorEmail, cityEvent))
            {
                return "id,name,email,status,group_size,created_at_utc";
            }

            var sb = new StringBuilder();
            sb.AppendLine("id,name,email,status,group_size,checked_in,qr_token,created_at_utc");

            foreach (var reg in _registrations.Where(x => x.EventId == eventId).OrderBy(x => x.Id))
            {
                sb.AppendLine(string.Join(',',
                    reg.Id,
                    CsvSafe(reg.Name),
                    CsvSafe(reg.Email),
                    reg.Status,
                    reg.GroupSize,
                    reg.IsCheckedIn,
                    CsvSafe(reg.QrToken),
                    reg.CreatedAtUtc.ToString("yyyy-MM-dd HH:mm")));
            }

            AddAudit(actorEmail, GetRoleByEmail(actorEmail), "ExportParticipantsCsv", "CityEvent", eventId, cityEvent.Title);
            return sb.ToString();
        }
    }

    public string BuildParticipantsSpreadsheetText(int eventId, string actorEmail)
    {
        lock (_lock)
        {
            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null || !CanManageEvent(actorEmail, cityEvent))
            {
                return "id\tname\temail\tstatus\tgroup_size\tcreated_at_utc";
            }

            var sb = new StringBuilder();
            sb.AppendLine("id\tname\temail\tstatus\tgroup_size\tchecked_in\tqr_token\tcreated_at_utc");

            foreach (var reg in _registrations.Where(x => x.EventId == eventId).OrderBy(x => x.Id))
            {
                sb.AppendLine(string.Join('\t',
                    reg.Id,
                    reg.Name,
                    reg.Email,
                    reg.Status,
                    reg.GroupSize,
                    reg.IsCheckedIn,
                    reg.QrToken,
                    reg.CreatedAtUtc.ToString("yyyy-MM-dd HH:mm")));
            }

            AddAudit(actorEmail, GetRoleByEmail(actorEmail), "ExportParticipantsXlsx", "CityEvent", eventId, cityEvent.Title);
            return sb.ToString();
        }
    }

    public string BuildCalendarIcs(CatalogFilterModel filter, AppRole role, string actorEmail)
    {
        lock (_lock)
        {
            var events = GetCatalogEvents(filter, role, actorEmail);
            var sb = new StringBuilder();

            sb.AppendLine("BEGIN:VCALENDAR");
            sb.AppendLine("VERSION:2.0");
            sb.AppendLine("PRODID:-//CityPulse//Events Calendar//RU");
            sb.AppendLine("CALSCALE:GREGORIAN");
            sb.AppendLine("METHOD:PUBLISH");

            foreach (var ev in events)
            {
                var start = DateTime.Parse($"{ev.Date:yyyy-MM-dd} {ev.Time}:00");
                var end = start.AddHours(2);

                sb.AppendLine("BEGIN:VEVENT");
                sb.AppendLine($"UID:citypulse-event-{ev.Id}@local");
                sb.AppendLine($"DTSTAMP:{DateTime.UtcNow:yyyyMMddTHHmmssZ}");
                sb.AppendLine($"DTSTART:{start:yyyyMMddTHHmmss}");
                sb.AppendLine($"DTEND:{end:yyyyMMddTHHmmss}");
                sb.AppendLine($"SUMMARY:{EscapeIcs(ev.Title)}");
                sb.AppendLine($"DESCRIPTION:{EscapeIcs(ev.FullDescription)}");
                sb.AppendLine($"LOCATION:{EscapeIcs(ev.Place)}");
                sb.AppendLine("END:VEVENT");
            }

            sb.AppendLine("END:VCALENDAR");

            AddAudit(actorEmail, GetRoleByEmail(actorEmail), "ExportCalendarIcs", "Calendar", 0, $"Events={events.Count}");
            return sb.ToString();
        }
    }

    private int GetAvailableSeatsUnsafe(int eventId)
    {
        var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
        if (cityEvent is null)
        {
            return 0;
        }

        if (cityEvent.Capacity <= 0)
        {
            return int.MaxValue;
        }

        var occupied = _registrations
            .Where(x => x.EventId == eventId)
            .Where(x => x.Status is RegistrationStatus.Confirmed or RegistrationStatus.Attended or RegistrationStatus.Created)
            .Sum(x => x.GroupSize);

        return Math.Max(0, cityEvent.Capacity - occupied);
    }

    private void PromoteFromWaitlistUnsafe(int eventId)
    {
        var available = GetAvailableSeatsUnsafe(eventId);
        if (available <= 0)
        {
            return;
        }

        var waitingList = _registrations
            .Where(x => x.EventId == eventId && x.Status == RegistrationStatus.WaitingList)
            .OrderBy(x => x.CreatedAtUtc)
            .ToList();

        foreach (var candidate in waitingList)
        {
            if (candidate.GroupSize > available)
            {
                continue;
            }

            candidate.Status = RegistrationStatus.Confirmed;
            candidate.UpdatedAtUtc = DateTime.UtcNow;
            available -= candidate.GroupSize;

            PushNotification(candidate.Email, NotificationChannel.InApp, "Место освободилось", "Ваша заявка из листа ожидания подтверждена.");

            if (available == 0)
            {
                break;
            }
        }
    }

    private static string NormalizeEmail(string? email) =>
        string.IsNullOrWhiteSpace(email)
            ? string.Empty
            : email.Trim().ToLowerInvariant();

    private static List<string> ParseTags(string csv)
    {
        return csv
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string CsvSafe(string value)
    {
        var clean = value.Replace('"', '\'');
        return $"\"{clean}\"";
    }

    private static string EscapeIcs(string value)
    {
        return value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace(";", "\\;", StringComparison.Ordinal)
            .Replace(",", "\\,", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\r", string.Empty, StringComparison.Ordinal);
    }

    private bool IsAdmin(string? email)
    {
        var normalized = NormalizeEmail(email);
        return _users.Any(x => x.Email.Equals(normalized, StringComparison.OrdinalIgnoreCase) && x.Role == AppRole.Admin);
    }

    private AppRole GetRoleByEmail(string? email)
    {
        var normalized = NormalizeEmail(email);
        var user = _users.FirstOrDefault(x => x.Email.Equals(normalized, StringComparison.OrdinalIgnoreCase));
        return user?.Role ?? AppRole.Guest;
    }

    private bool CanManageEvent(string? actorEmail, CityEvent cityEvent)
    {
        var normalized = NormalizeEmail(actorEmail);
        var actorRole = GetRoleByEmail(normalized);
        if (actorRole == AppRole.Admin)
        {
            return true;
        }

        return cityEvent.OrganizerEmail.Equals(normalized, StringComparison.OrdinalIgnoreCase);
    }

    private bool IsVenueBusy(string place, DateOnly date, string time)
    {
        return _events.Any(x =>
            x.Status != EventStatus.Cancelled &&
            x.Status != EventStatus.Archived &&
            x.Place.Equals(place, StringComparison.OrdinalIgnoreCase) &&
            x.Date == date &&
            x.Time == time);
    }

    private void PushNotification(string recipientEmail, NotificationChannel channel, string title, string message)
    {
        var email = NormalizeEmail(recipientEmail);
        if (string.IsNullOrWhiteSpace(email))
        {
            return;
        }

        var settings = GetNotificationSettings(email);
        var allowed = channel switch
        {
            NotificationChannel.Email => settings.EmailEnabled,
            NotificationChannel.Push => settings.PushEnabled,
            NotificationChannel.Telegram => settings.TelegramEnabled,
            NotificationChannel.InApp => settings.InAppEnabled,
            _ => true
        };

        if (!allowed)
        {
            return;
        }

        _notifications.Add(new UserNotification
        {
            Id = _nextNotificationId++,
            RecipientEmail = email,
            Channel = channel,
            Title = title,
            Message = message,
            IsRead = false,
            CreatedAtUtc = DateTime.UtcNow
        });
    }

    private void NotifyParticipantsForEvent(int eventId, NotificationChannel channel, string title, string message)
    {
        var recipients = _registrations
            .Where(x => x.EventId == eventId)
            .Where(x => x.Status is RegistrationStatus.Created or RegistrationStatus.Confirmed or RegistrationStatus.WaitingList)
            .Select(x => x.Email)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var recipient in recipients)
        {
            PushNotification(recipient, channel, title, message);
        }
    }

    private void AddAudit(string actorEmail, AppRole actorRole, string action, string entityType, int entityId, string details)
    {
        _auditLog.Add(new AuditLogEntry
        {
            Id = _nextAuditId++,
            ActorEmail = NormalizeEmail(actorEmail),
            ActorRole = actorRole,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Details = details,
            CreatedAtUtc = DateTime.UtcNow
        });
    }

    private void IndexDirectories()
    {
        _categories.Clear();
        _districts.Clear();
        _tags.Clear();

        foreach (var cityEvent in _events)
        {
            IndexDirectoriesForEvent(cityEvent);
        }

        foreach (var venue in _venues)
        {
            _districts.Add(venue.District);
        }
    }

    private void IndexDirectoriesForEvent(CityEvent cityEvent)
    {
        _categories.Add(cityEvent.Category);
        _districts.Add(cityEvent.District);
        foreach (var tag in cityEvent.Tags)
        {
            _tags.Add(tag);
        }
    }

    private static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double radius = 6371;
        double dLat = ToRadians(lat2 - lat1);
        double dLon = ToRadians(lon2 - lon1);

        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(ToRadians(lat1)) * Math.Cos(ToRadians(lat2)) *
                Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        return radius * c;
    }

    private static double ToRadians(double angle) => Math.PI * angle / 180.0;

    private List<UserAccount> SeedUsers() =>
    [
        new()
        {
            Id = 1,
            Name = "Анна Участник",
            Email = "user@citypulse.local",
            Password = "user123",
            Role = AppRole.User,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-30)
        },
        new()
        {
            Id = 2,
            Name = "Ольга Организатор",
            Email = "organizer@citypulse.local",
            Password = "organizer123",
            Role = AppRole.Organizer,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-60)
        },
        new()
        {
            Id = 3,
            Name = "Ирина Админ",
            Email = "admin@citypulse.local",
            Password = "admin123",
            Role = AppRole.Admin,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-90)
        },
        new()
        {
            Id = 4,
            Name = "Мария Культура",
            Email = "culture@citypulse.local",
            Password = "culture123",
            Role = AppRole.Organizer,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-50)
        },
        new()
        {
            Id = 5,
            Name = "Сергей Спорт",
            Email = "sport@citypulse.local",
            Password = "sport123",
            Role = AppRole.Organizer,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-40)
        }
    ];

    private List<Venue> SeedVenues() =>
    [
        new()
        {
            Id = 1,
            Name = "Площадь Свободы",
            Address = "ул. Центральная, 1",
            District = "Центральный",
            Description = "Главная городская площадь для массовых мероприятий.",
            Capacity = 500,
            IsAccessible = true,
            IsPublic = true,
            Latitude = 55.7558,
            Longitude = 37.6173
        },
        new()
        {
            Id = 2,
            Name = "Парк Горького",
            Address = "Крымский Вал, 9",
            District = "Южный",
            Description = "Большая парковая территория для спорта и отдыха.",
            Capacity = 400,
            IsAccessible = true,
            IsPublic = true,
            Latitude = 55.7298,
            Longitude = 37.6037
        },
        new()
        {
            Id = 3,
            Name = "Библиотека им. Некрасова",
            Address = "Бауманская ул., 58",
            District = "Восточный",
            Description = "Образовательная площадка с лекционными залами.",
            Capacity = 120,
            IsAccessible = true,
            IsPublic = true,
            Latitude = 55.7683,
            Longitude = 37.6451
        },
        new()
        {
            Id = 4,
            Name = "Креативное пространство Хлебозавод",
            Address = "Новодмитровская ул., 1",
            District = "Северный",
            Description = "Многофункциональная площадка для сообществ и выставок.",
            Capacity = 250,
            IsAccessible = true,
            IsPublic = true,
            Latitude = 55.8041,
            Longitude = 37.5831
        }
    ];

    private List<CityEvent> SeedEvents() =>
    [
        new()
        {
            Id = 1,
            Title = "Фестиваль уличной музыки",
            ShortDescription = "Главная музыкальная сцена на центральной площади.",
            FullDescription = "Открытые выступления городских музыкантов, вечерний джем и зоны семейного отдыха.",
            Category = "Культура",
            Tags = ["музыка", "фестиваль", "город"],
            District = "Центральный",
            Format = EventFormat.Offline,
            AgeRestriction = "12+",
            AccessibilityLabel = "Пандусы, доступная среда",
            Date = new DateOnly(2026, 3, 8),
            Time = "17:00",
            Place = "Площадь Свободы",
            Latitude = 55.7558,
            Longitude = 37.6173,
            Capacity = 350,
            RegistrationLimitPerUser = 4,
            RegistrationDeadline = new DateOnly(2026, 3, 7),
            Price = 0,
            OrganizerEmail = "culture@citypulse.local",
            OrganizerName = "Департамент культуры",
            Status = EventStatus.Published,
            ContactInfo = "culture@citypulse.local",
            ExternalLink = "https://citypulse.local/events/1",
            CoverImageUrl = "https://images.unsplash.com/photo-1459749411175-04bf5292ceea",
            ParticipationRules = "Соблюдайте общественный порядок.",
            CancellationPolicy = "Отмена регистрации до 24 часов.",
            DataPolicy = "Данные используются только для регистрации.",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-20),
            UpdatedAtUtc = DateTime.UtcNow.AddDays(-2),
            Sessions =
            [
                new() { Id = 1, Date = new DateOnly(2026, 3, 8), StartTime = "17:00", EndTime = "21:00" }
            ]
        },
        new()
        {
            Id = 2,
            Title = "Утренняя пробежка в парке",
            ShortDescription = "Открытая спортивная тренировка в городском парке.",
            FullDescription = "Совместная тренировка с инструктором для любого уровня подготовки, вода и медпункт на месте.",
            Category = "Спорт",
            Tags = ["здоровье", "спорт", "парк"],
            District = "Южный",
            Format = EventFormat.Offline,
            AgeRestriction = "6+",
            AccessibilityLabel = "Ровные покрытия, доступные входы",
            Date = new DateOnly(2026, 3, 12),
            Time = "08:30",
            Place = "Парк Горького",
            Latitude = 55.7298,
            Longitude = 37.6037,
            Capacity = 120,
            RegistrationLimitPerUser = 2,
            RegistrationDeadline = new DateOnly(2026, 3, 11),
            Price = 0,
            OrganizerEmail = "sport@citypulse.local",
            OrganizerName = "Городской спортцентр",
            Status = EventStatus.Published,
            ContactInfo = "sport@citypulse.local",
            ExternalLink = "https://citypulse.local/events/2",
            ParticipationRules = "Удобная обувь и спортивная одежда обязательны.",
            CancellationPolicy = "Свободная отмена.",
            DataPolicy = "Данные используются для учета посещаемости.",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-19),
            UpdatedAtUtc = DateTime.UtcNow.AddDays(-1),
            Sessions =
            [
                new() { Id = 1, Date = new DateOnly(2026, 3, 12), StartTime = "08:30", EndTime = "10:00" },
                new() { Id = 2, Date = new DateOnly(2026, 3, 19), StartTime = "08:30", EndTime = "10:00" }
            ],
            IsRecurring = true,
            RecurrenceRule = "FREQ=WEEKLY;COUNT=2"
        },
        new()
        {
            Id = 3,
            Title = "Лекция по цифровой грамотности",
            ShortDescription = "Вечерняя лекция и практикум по кибербезопасности.",
            FullDescription = "Практикум по кибербезопасности и современным онлайн-сервисам для горожан с разбором кейсов.",
            Category = "Образование",
            Tags = ["лекция", "цифровая грамотность", "безопасность"],
            District = "Восточный",
            Format = EventFormat.Hybrid,
            AgeRestriction = "16+",
            AccessibilityLabel = "Лифт, субтитры для онлайн-трансляции",
            Date = new DateOnly(2026, 3, 12),
            Time = "19:00",
            Place = "Библиотека им. Некрасова",
            Latitude = 55.7683,
            Longitude = 37.6451,
            Capacity = 80,
            RegistrationLimitPerUser = 1,
            RegistrationDeadline = new DateOnly(2026, 3, 11),
            Price = 490,
            OrganizerEmail = "edu@citypulse.local",
            OrganizerName = "Городской ИТ-центр",
            Status = EventStatus.Published,
            ContactInfo = "edu@citypulse.local",
            ExternalLink = "https://citypulse.local/events/3",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-18),
            UpdatedAtUtc = DateTime.UtcNow.AddDays(-1),
            Sessions =
            [
                new() { Id = 1, Date = new DateOnly(2026, 3, 12), StartTime = "19:00", EndTime = "21:00" }
            ]
        },
        new()
        {
            Id = 4,
            Title = "Ярмарка локальных проектов",
            ShortDescription = "Презентации общественных инициатив и волонтерских команд.",
            FullDescription = "Открытые стенды локальных инициатив, встречи с волонтерами и сбор обратной связи от горожан.",
            Category = "Сообщество",
            Tags = ["волонтерство", "сообщество", "инициативы"],
            District = "Северный",
            Format = EventFormat.Offline,
            AgeRestriction = "0+",
            AccessibilityLabel = "Базовая доступность",
            Date = new DateOnly(2026, 3, 22),
            Time = "13:00",
            Place = "Креативное пространство Хлебозавод",
            Latitude = 55.8041,
            Longitude = 37.5831,
            Capacity = 200,
            RegistrationLimitPerUser = 3,
            RegistrationDeadline = new DateOnly(2026, 3, 20),
            Price = 0,
            OrganizerEmail = "organizer@citypulse.local",
            OrganizerName = "Команда Город Вместе",
            Status = EventStatus.SubmittedForReview,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-12),
            UpdatedAtUtc = DateTime.UtcNow.AddDays(-3)
        },
        new()
        {
            Id = 5,
            Title = "Кино под открытым небом",
            ShortDescription = "Вечерний показ короткометражных фильмов.",
            FullDescription = "Просмотр короткометражных фильмов и обсуждение с режиссерами, зона пледов и теплых напитков.",
            Category = "Культура",
            Tags = ["кино", "вечер", "обсуждение"],
            District = "Центральный",
            Format = EventFormat.Offline,
            AgeRestriction = "12+",
            AccessibilityLabel = "Базовая доступность",
            Date = new DateOnly(2026, 3, 28),
            Time = "20:30",
            Place = "Сад Эрмитаж",
            Latitude = 55.7703,
            Longitude = 37.6112,
            Capacity = 90,
            RegistrationLimitPerUser = 2,
            RegistrationDeadline = new DateOnly(2026, 3, 27),
            Price = 300,
            OrganizerEmail = "organizer@citypulse.local",
            OrganizerName = "Команда Город Вместе",
            Status = EventStatus.Draft,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-8),
            UpdatedAtUtc = DateTime.UtcNow.AddDays(-1)
        },
        new()
        {
            Id = 6,
            Title = "Мастер-класс по урбанистике",
            ShortDescription = "Практическая сессия по развитию общественных пространств.",
            FullDescription = "Командная работа над сценариями благоустройства района с финальной презентацией решений.",
            Category = "Образование",
            Tags = ["урбанистика", "мастер-класс", "район"],
            District = "Западный",
            Format = EventFormat.Online,
            AgeRestriction = "18+",
            AccessibilityLabel = "Субтитры, запись эфира",
            Date = new DateOnly(2026, 4, 3),
            Time = "18:30",
            Place = "Онлайн-платформа CityPulse",
            Latitude = 55.7512,
            Longitude = 37.6184,
            Capacity = 150,
            RegistrationLimitPerUser = 1,
            RegistrationDeadline = new DateOnly(2026, 4, 2),
            Price = 0,
            OrganizerEmail = "organizer@citypulse.local",
            OrganizerName = "Команда Город Вместе",
            Status = EventStatus.Rejected,
            ModerationNote = "Нужно уточнить программу и спикеров.",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-7),
            UpdatedAtUtc = DateTime.UtcNow.AddDays(-1)
        }
    ];

    private void SeedReports()
    {
        _reports.AddRange(
        [
            new ContentReport
            {
                Id = _nextReportId++,
                ReporterEmail = "user@citypulse.local",
                TargetType = "Комментарий",
                TargetId = 1,
                Reason = "Спам-сообщение в комментариях",
                Status = ReportStatus.Open,
                CreatedAtUtc = DateTime.UtcNow.AddDays(-1)
            },
            new ContentReport
            {
                Id = _nextReportId++,
                ReporterEmail = "user@citypulse.local",
                TargetType = "Событие",
                TargetId = 6,
                Reason = "Недостаточно информации о программе",
                Status = ReportStatus.InProgress,
                CreatedAtUtc = DateTime.UtcNow.AddHours(-6)
            }
        ]);
    }
}
