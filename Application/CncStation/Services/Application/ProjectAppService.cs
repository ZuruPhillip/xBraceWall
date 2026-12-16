using Station.Security;
using AutoMapper;
using CncStation.EntityFrameworkCore;
using CncStation.Models.Dtos;
using CncStation.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CncStation.Services.Application
{
    /// <summary>
    /// 项目批次查询应用服务（基于 IDbContextFactory，每个方法独立 DbContext）
    /// </summary>
    public class ProjectAppService : IProjectAppService
    {
        private readonly IDbContextFactory<CncDbContext> _dbFactory;
        private readonly IMapper _mapper;
        private readonly WorkstationAuthorization _authorization;
        private readonly ILogger<ProjectAppService> _logger;

        public ProjectAppService(
            IDbContextFactory<CncDbContext> dbFactory,
            IMapper mapper,
            WorkstationAuthorization authorization, ILogger<ProjectAppService> logger)
        {
            _authorization = authorization;
            _dbFactory = dbFactory;
            _mapper = mapper;
            _logger = logger;
        }

        // ==================== 查询 ====================

        public async Task<List<ProjectDto>> GetAllProjectsAsync()
        {
            await using var db = await _dbFactory.CreateDbContextAsync();

            var entities = await db.Projects
                .AsNoTracking()
                .OrderByDescending(p => p.ImportTime)
                .ToListAsync();

            return _mapper.Map<List<ProjectDto>>(entities);
        }

        // ==================== 新增 ====================

        public async Task<long> CreateProjectAsync(
            string projectName,
            string sourceFolderPath,
            string hostName,
            string importedBy,
            int totalWalls)
        {
            importedBy = (await _authorization.RequireAsync(Permission.EditWall)).Username;
            await using var db = await _dbFactory.CreateDbContextAsync();

            var project = new ProjectEntity(
                projectName,
                sourceFolderPath,
                hostName,
                importedBy,
                totalWalls);

            await db.Projects.AddAsync(project);
            await db.SaveChangesAsync();

            _logger.LogInformation(
                "创建项目批次: {ProjectName}, 共 {Total} 面墙",
                projectName, totalWalls);

            return project.Id;
        }
    }
}