using FluentValidation;
using ParkGate.Application.Common;
using ParkGate.Application.Ports.Persistence;
using ParkGate.Application.Security;
using ParkGate.Application.Workstations.DTOs;
using ParkGate.Domain.Enums;

namespace ParkGate.Application.Workstations.Services;

public sealed class WorkstationService : IWorkstationService
{
    private readonly PasswordConfirmationStore _confirmations;
    private readonly IUnitOfWorkFactory _uowFactory;
    private readonly ICurrentUser _currentUser;
    private readonly ICurrentWorkstation _currentWorkstation;
    private readonly IValidator<UpdateWorkstationRequest> _updateValidator;

    public WorkstationService(
        IUnitOfWorkFactory uowFactory,
        ICurrentUser currentUser,
        ICurrentWorkstation currentWorkstation,
        IValidator<UpdateWorkstationRequest> updateValidator,
        PasswordConfirmationStore confirmations)
    {
        _confirmations = confirmations;
        _uowFactory = uowFactory;
        _currentUser = currentUser;
        _currentWorkstation = currentWorkstation;
        _updateValidator = updateValidator;
    }

    public async Task<IReadOnlyList<WorkstationDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var uow = _uowFactory.Create();
        var workstations = await uow.Workstations.GetAllAsync(cancellationToken);
        return workstations.Select(w => w.ToDto()).ToList();
    }

    public async Task<Result<WorkstationDto>> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var uow = _uowFactory.Create();
        var workstation = await uow.Workstations.GetByIdAsync(id, cancellationToken);
        if (workstation is null)
        {
            return Errors.Workstation.NotFound;
        }

        return workstation.ToDto();
    }

    public async Task<Result<WorkstationDto>> UpdateAsync(UpdateWorkstationRequest request, string? confirmationToken = null, CancellationToken cancellationToken = default)
    {
        // ADR-034: types change only from an office. The permission already says so; the explicit check keeps the
        // rule even if the permission table changes.
        if (!_currentUser.Has(Permission.ManageWorkstations) || _currentWorkstation.Type != WorkstationType.Office)
        {
            return Errors.General.Forbidden;
        }

        var validation = await _updateValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return validation.ToError();
        }

        await using var uow = _uowFactory.Create();
        var workstation = await uow.Workstations.GetByIdAsync(request.Id, cancellationToken);
        if (workstation is null)
        {
            return Errors.Workstation.NotFound;
        }

        var oldType = workstation.Type;
        if (request.Type != oldType && workstation.Id == _currentWorkstation.WorkstationId)
        {
            // T11.9 (Osama, 2026-12-02): the office never demotes itself, or nobody could reach management until IT
            // runs Set-OfficeWorkstation.sql. Another office changes it, or IT does.
            return Errors.Workstation.CannotChangeOwnType;
        }

        if (request.Type != oldType && !_confirmations.TryConsume(confirmationToken, _currentUser, _currentWorkstation))
        {
            // ADR-034 rule 4: changing what a machine is for needs the user's own password again.
            return Errors.Auth.PasswordConfirmationRequired;
        }

        workstation.Update(request.DisplayName, request.Type);
        await uow.AddAuditAsync(
            action: "WorkstationUpdated",
            userId: _currentUser.UserId,
            workstationId: _currentWorkstation.WorkstationId,
            entityName: nameof(Domain.Entities.Workstation),
            entityId: workstation.Id.ToString(),
            detailsJson: AuditDetails.ToJson(new { workstation.DisplayName, OldType = oldType.ToString(), Type = workstation.Type.ToString() }),
            cancellationToken: cancellationToken);

        await uow.SaveChangesAsync(cancellationToken);

        return workstation.ToDto();
    }

    public async Task<Result> DeactivateAsync(int id, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.Has(Permission.ManageWorkstations))
        {
            return Errors.General.Forbidden;
        }

        await using var uow = _uowFactory.Create();
        var workstation = await uow.Workstations.GetByIdAsync(id, cancellationToken);
        if (workstation is null)
        {
            return Errors.Workstation.NotFound;
        }

        workstation.Deactivate();
        await uow.AddAuditAsync(
            action: "WorkstationDeactivated",
            userId: _currentUser.UserId,
            workstationId: _currentWorkstation.WorkstationId,
            entityName: nameof(Domain.Entities.Workstation),
            entityId: workstation.Id.ToString(),
            cancellationToken: cancellationToken);

        await uow.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }

    public async Task<Result> ReactivateAsync(int id, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.Has(Permission.ManageWorkstations))
        {
            return Errors.General.Forbidden;
        }

        await using var uow = _uowFactory.Create();
        var workstation = await uow.Workstations.GetByIdAsync(id, cancellationToken);
        if (workstation is null)
        {
            return Errors.Workstation.NotFound;
        }

        workstation.Activate();
        await uow.AddAuditAsync(
            action: "WorkstationReactivated",
            userId: _currentUser.UserId,
            workstationId: _currentWorkstation.WorkstationId,
            entityName: nameof(Domain.Entities.Workstation),
            entityId: workstation.Id.ToString(),
            cancellationToken: cancellationToken);

        await uow.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }
}
