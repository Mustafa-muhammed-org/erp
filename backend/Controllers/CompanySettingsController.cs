using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/company/settings")]
[Route("api/v1/company/settings")]
public class CompanySettingsController : ControllerBase
{
    private readonly ITenantFeatureService _featureService;
    private readonly ILogger<CompanySettingsController> _logger;
    private readonly IAuditLogService _auditLogService;

    public CompanySettingsController(
        ITenantFeatureService featureService,
        ILogger<CompanySettingsController> logger,
        IAuditLogService auditLogService)
    {
        _featureService = featureService;
        _logger = logger;
        _auditLogService = auditLogService;
    }

    /// <summary>
    /// GET /api/company/settings
    /// Retrieves full tenant configuration, business industry preset, and all 10 feature flags.
    /// Used by Next.js frontend to apply dynamic UI gating.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<CompanySettingsResponseDto>>> GetSettings(CancellationToken ct)
    {
        var tenantIdStr = User.FindFirst("tenant_id")?.Value 
            ?? User.FindFirst("TenantId")?.Value;

        var tenantSlug = User.FindFirst("tenant_slug")?.Value;

        if (Guid.TryParse(tenantIdStr, out var tenantId))
        {
            var settings = await _featureService.GetCompanySettingsAsync(tenantId, ct);
            if (settings != null)
            {
                return Ok(ApiResponse<CompanySettingsResponseDto>.Ok(settings));
            }
        }

        // In-Memory Fallback if slug provided (demo accounts)
        var matched = AuthController.GetTenantRecordBySlug(tenantSlug ?? "m");
        if (matched != null)
        {
            var demoSettings = new CompanySettingsResponseDto
            {
                TenantId = Guid.TryParse(matched.Id, out var parsed) ? parsed : Guid.NewGuid(),
                TenantName = matched.Name,
                TenantSlug = matched.Slug,
                CountryCode = matched.CountryCode,
                Currency = matched.Currency,
                Plan = matched.Plan,
                BusinessPreset = matched.BusinessPreset,
                BusinessPresetName = BusinessPresetFactory.GetPresetArabicName(matched.BusinessPreset),
                Features = matched.Features,
                MaxBranches = matched.MaxBranches,
                MaxUsers = matched.MaxUsers,
                IsActive = matched.IsActive
            };
            return Ok(ApiResponse<CompanySettingsResponseDto>.Ok(demoSettings));
        }

        return NotFound(ApiResponse<CompanySettingsResponseDto>.Fail("ERR_TENANT_NOT_FOUND", "TENANT"));
    }

    /// <summary>
    /// PUT /api/company/settings
    /// Updates tenant settings and feature flags (such as enableBarcodeScales).
    /// Saves to PostgreSQL and immediately invalidates/refreshes Redis cache (tenant:{tenantId}:features).
    /// </summary>
    [HasPermission(Permissions.System.SettingsManage)]
    [HttpPut]
    public async Task<ActionResult<ApiResponse<CompanySettingsResponseDto>>> UpdateSettings([FromBody] UpdateFeaturesRequestDto request, CancellationToken ct)
    {
        var tenantIdStr = User.FindFirst("tenant_id")?.Value 
            ?? User.FindFirst("TenantId")?.Value;

        var tenantSlug = User.FindFirst("tenant_slug")?.Value;

        if (Guid.TryParse(tenantIdStr, out var tenantId))
        {
            var previousSettings = await _featureService.GetCompanySettingsAsync(tenantId, ct);
            var updatedFeatures = await _featureService.UpdateFeaturesAsync(tenantId, request, ct);
            var freshSettings = await _featureService.GetCompanySettingsAsync(tenantId, ct);
            if (freshSettings != null)
            {
                await _auditLogService.LogAndSaveAsync(
                    action: "COMPANY_SETTINGS_UPDATED",
                    entityName: "settings",
                    entityId: freshSettings.TenantSlug ?? tenantId.ToString(),
                    oldValues: previousSettings != null ? new
                    {
                        businessPreset = previousSettings.BusinessPreset,
                        enableBarcodeScales = previousSettings.Features.EnableBarcodeScales,
                        enablePOS = previousSettings.Features.EnablePOS,
                        multiWarehouse = previousSettings.Features.MultiWarehouse,
                        enableInstallments = previousSettings.Features.EnableInstallments,
                        enableSerialNumbers = previousSettings.Features.EnableSerialNumbers,
                        enableVariants = previousSettings.Features.EnableVariants,
                        enableMultiCurrency = previousSettings.Features.EnableMultiCurrency,
                        enableCreditLimits = previousSettings.Features.EnableCreditLimits,
                        enableExpiryDates = previousSettings.Features.EnableExpiryDates,
                        enablePrepSlipPrint = previousSettings.Features.EnablePrepSlipPrint,
                        prepPrinterName = previousSettings.Features.PrepPrinterName,
                        prepSlipPaperWidth = previousSettings.Features.PrepSlipPaperWidth
                    } : null,
                    newValues: new
                    {
                        businessPreset = freshSettings.BusinessPreset,
                        enableBarcodeScales = freshSettings.Features.EnableBarcodeScales,
                        enablePOS = freshSettings.Features.EnablePOS,
                        multiWarehouse = freshSettings.Features.MultiWarehouse,
                        enableInstallments = freshSettings.Features.EnableInstallments,
                        enableSerialNumbers = freshSettings.Features.EnableSerialNumbers,
                        enableVariants = freshSettings.Features.EnableVariants,
                        enableMultiCurrency = freshSettings.Features.EnableMultiCurrency,
                        enableCreditLimits = freshSettings.Features.EnableCreditLimits,
                        enableExpiryDates = freshSettings.Features.EnableExpiryDates,
                        enablePrepSlipPrint = freshSettings.Features.EnablePrepSlipPrint,
                        prepPrinterName = freshSettings.Features.PrepPrinterName,
                        prepSlipPaperWidth = freshSettings.Features.PrepSlipPaperWidth
                    },
                    tenantIdOverride: tenantId,
                    ct: ct);

                if (!string.IsNullOrEmpty(tenantSlug))
                {
                    AuthController.UpdateTenantFeaturesInMemory(tenantSlug, updatedFeatures.BusinessPreset, updatedFeatures.Features);
                }
                return Ok(ApiResponse<CompanySettingsResponseDto>.Ok(freshSettings));
            }
        }

        // Demo / in-memory tenant update
        var matched = AuthController.GetTenantRecordBySlug(tenantSlug ?? "m");
        if (matched != null)
        {
            var features = matched.Features.Clone();
            if (request.EnableBarcodeScales.HasValue) features.EnableBarcodeScales = request.EnableBarcodeScales.Value;
            if (request.EnablePOS.HasValue) features.EnablePOS = request.EnablePOS.Value;
            if (request.MultiWarehouse.HasValue) features.MultiWarehouse = request.MultiWarehouse.Value;
            if (request.EnableInstallments.HasValue) features.EnableInstallments = request.EnableInstallments.Value;
            var serialToggle = request.EnableSerialTrackingModule ?? request.EnableSerialNumbers;
            if (serialToggle.HasValue) features.EnableSerialNumbers = serialToggle.Value;
            if (request.EnableVariants.HasValue) features.EnableVariants = request.EnableVariants.Value;
            if (request.EnableMultiCurrency.HasValue) features.EnableMultiCurrency = request.EnableMultiCurrency.Value;
            if (request.EnableCreditLimits.HasValue) features.EnableCreditLimits = request.EnableCreditLimits.Value;
            if (request.EnableExpiryDates.HasValue) features.EnableExpiryDates = request.EnableExpiryDates.Value;

            matched.Features = features;
            AuthController.UpdateTenantFeaturesInMemory(matched.Slug, matched.BusinessPreset, features);

            var demoSettings = new CompanySettingsResponseDto
            {
                TenantId = Guid.TryParse(matched.Id, out var parsed) ? parsed : Guid.NewGuid(),
                TenantName = matched.Name,
                TenantSlug = matched.Slug,
                CountryCode = matched.CountryCode,
                Currency = matched.Currency,
                Plan = matched.Plan,
                BusinessPreset = matched.BusinessPreset,
                BusinessPresetName = BusinessPresetFactory.GetPresetArabicName(matched.BusinessPreset),
                Features = matched.Features,
                MaxBranches = matched.MaxBranches,
                MaxUsers = matched.MaxUsers,
                IsActive = matched.IsActive
            };
            return Ok(ApiResponse<CompanySettingsResponseDto>.Ok(demoSettings));
        }

        return NotFound(ApiResponse<CompanySettingsResponseDto>.Fail("ERR_TENANT_NOT_FOUND", "TENANT"));
    }
}

