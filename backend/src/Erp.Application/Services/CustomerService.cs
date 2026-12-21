using System.Linq.Expressions;
using Erp.Application.Common.Extensions;
using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Models;
using Erp.Application.DTOs.Sales;
using Erp.Application.Interfaces;
using Erp.Domain.Entities;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Erp.Application.Services;

public class CustomerService : ICustomerService
{
    private static readonly Dictionary<string, Expression<Func<Customer, object>>> Sortable = new()
    {
        ["name"] = c => c.Name,
        ["createdat"] = c => c.CreatedAt
    };

    private readonly IUnitOfWork _uow;
    private readonly ILogger<CustomerService> _logger;

    public CustomerService(IUnitOfWork uow, ILogger<CustomerService> logger)
    {
        _uow = uow;
        _logger = logger;
    }

    public async Task<PagedResult<CustomerDto>> GetPagedAsync(CustomerQuery query, CancellationToken ct = default)
    {
        IQueryable<Customer> customers = _uow.Repository<Customer>().Query()
            .AsNoTracking()
            .Include(c => c.Orders);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            customers = customers.Where(c =>
                c.Name.ToLower().Contains(term) ||
                (c.Email != null && c.Email.ToLower().Contains(term)) ||
                (c.Phone != null && c.Phone.Contains(term)));
        }

        customers = customers.ApplySort(query, Sortable, c => c.Name);
        return await customers.ToPagedResultAsync(query, ToDto, ct);
    }

    public async Task<CustomerDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var customer = await _uow.Repository<Customer>().Query().AsNoTracking()
            .Include(c => c.Orders).FirstOrDefaultAsync(c => c.Id == id, ct)
            ?? throw new NotFoundException("Customer", id);

        return ToDto(customer);
    }

    public async Task<CustomerDto> CreateAsync(CreateCustomerRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw Validation(nameof(request.Name), "Customer name is required.");

        var email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim().ToLowerInvariant();
        if (email is not null && !email.Contains('@'))
            throw Validation(nameof(request.Email), "The email address is not valid.");

        if (email is not null && await _uow.Repository<Customer>().ExistsAsync(c => c.Email == email, ct))
            throw new ConflictException($"A customer with email '{email}' already exists.");

        var customer = new Customer
        {
            Name = request.Name.Trim(),
            Email = email,
            Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim(),
            Address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim()
        };

        await _uow.Repository<Customer>().AddAsync(customer, ct);
        await _uow.SaveChangesAsync(ct);
        _logger.LogInformation("Customer {Name} created", customer.Name);

        return ToDto(customer);
    }

    public async Task<CustomerDto> UpdateAsync(Guid id, UpdateCustomerRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw Validation(nameof(request.Name), "Customer name is required.");

        var customer = await _uow.Repository<Customer>().Query()
            .Include(c => c.Orders).FirstOrDefaultAsync(c => c.Id == id, ct)
            ?? throw new NotFoundException("Customer", id);

        var email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim().ToLowerInvariant();
        if (email is not null && await _uow.Repository<Customer>().ExistsAsync(c => c.Email == email && c.Id != id, ct))
            throw new ConflictException($"A customer with email '{email}' already exists.");

        customer.Name = request.Name.Trim();
        customer.Email = email;
        customer.Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim();
        customer.Address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim();

        _uow.Repository<Customer>().Update(customer);
        await _uow.SaveChangesAsync(ct);
        return ToDto(customer);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var customer = await _uow.Repository<Customer>().GetByIdAsync(id, ct)
                       ?? throw new NotFoundException("Customer", id);

        var orders = await _uow.Repository<Order>().CountAsync(o => o.CustomerId == id, ct);
        if (orders > 0)
            throw new ConflictException($"This customer has {orders} order(s) and cannot be deleted.");

        _uow.Repository<Customer>().Remove(customer);
        await _uow.SaveChangesAsync(ct);
        _logger.LogInformation("Customer {CustomerId} soft-deleted", id);
    }

    private static CustomerDto ToDto(Customer customer) => new(
        customer.Id, customer.Name, customer.Email, customer.Phone, customer.Address,
        customer.Orders.Count(o => !o.IsDeleted), customer.CreatedAt);

    private static ValidationAppException Validation(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = new[] { message } });
}
