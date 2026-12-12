using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;


namespace ExpenseTracker.API
{
    [Authorize]
    [Route("api/[controller]")]
    [ApiController]
    public class TransactionController : ControllerBase
    {
        private readonly ITransactionRepository _transactionRepository;
        private readonly ICategoryRepository _categoryRepository;

        public TransactionController(
            ITransactionRepository transactionRepository,
            ICategoryRepository categoryRepository)
        {
            _transactionRepository = transactionRepository ?? throw new ArgumentNullException(nameof(transactionRepository));
            _categoryRepository = categoryRepository ?? throw new ArgumentNullException(nameof(categoryRepository));
        }

        [HttpGet]
        public async Task<ActionResult<IEnumerable<TransactionDto>>> GetTransactions([FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate)
        {
            var currentUserId = Guid.Parse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value);

            fromDate ??= DateTime.UtcNow.AddMonths(-12);
            toDate ??= DateTime.UtcNow;

            if (fromDate > toDate)
            {
                return BadRequest("From date cannot be later than to date.");
            }

            var transactions = await _transactionRepository.GetTransactionsByUserAndDateAsync(currentUserId, fromDate.Value, toDate.Value);

            var transactionDtos = transactions.Select(t => new TransactionDto
            {
                Id = t.Id,
                Description = t.Description,
                Amount = t.Amount,
                Date = t.Date,
                CategoryId = t.CategoryId,
                CategoryName = t.Category?.Name,
                UserId = t.UserId,
                TransactionType = t.TransactionType,
                MccCode = t.MccCode,
                IsManuallyCategorized = t.IsManuallyCategorized,
                TransactionCategories = t.TransactionCategories.Select(tc => new TransactionCategoryDto
                {
                    CategoryId = tc.CategoryId,
                    CategoryName = tc.Category?.Name,
                    IsBaseCategory = tc.IsBaseCategory
                }).ToList()
            }).ToList();
            return Ok(transactionDtos);
        }

        [HttpGet("category/{categoryId}")]
        public async Task<ActionResult<IEnumerable<TransactionDto>>> GetTransactionsByCategory(Guid categoryId, [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 15, [FromQuery] bool all = false)
        {
            var currentUserId = Guid.Parse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value);
            var transactions = all
                ? await _transactionRepository.GetTransactionsByCategoriesAsync(categoryId, currentUserId)
                : await _transactionRepository.GetTransactionsByCategoriesAsync(categoryId, currentUserId, pageNumber, pageSize);

            if (!transactions.Any())
            {
                return NotFound("No transactions found for this category and user.");
            }

            var transactionDtos = transactions.Select(t => new TransactionDto
            {
                Id = t.Id,
                Description = t.Description,
                Amount = t.Amount,
                Date = t.Date,
                CategoryId = t.CategoryId,
                CategoryName = t.Category?.Name,
                UserId = t.UserId,
                TransactionType = t.TransactionType,
                MccCode = t.MccCode,
                IsManuallyCategorized = t.IsManuallyCategorized,
                TransactionCategories = t.TransactionCategories.Select(tc => new TransactionCategoryDto
                {
                    CategoryId = tc.CategoryId,
                    CategoryName = tc.Category?.Name,
                    IsBaseCategory = tc.IsBaseCategory
                }).ToList()
            }).ToList();

            return Ok(transactionDtos);
        }

        [HttpPost("update-category")]
        public async Task<IActionResult> UpdateTransactionCategories([FromBody] UpdateTransactionCategoryRequest request)
        {
            if (request.TransactionIds == null || !request.TransactionIds.Any())
            {
                return BadRequest("Transaction IDs list cannot be empty.");
            }

            if (request.CategoryId == Guid.Empty)
            {
                return BadRequest("Category ID cannot be empty.");
            }

            var category = await _categoryRepository.GetByIdAsync(request.CategoryId);
            if (category == null || !category.IsBuiltIn)
            {
                return BadRequest("Base category must be an existing built-in category.");
            }

            var currentUserId = Guid.Parse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value);
            var transactionIds = request.TransactionIds.Distinct().ToList();

            // Every id must exist and belong to the caller. Unknown and foreign ids get the same
            // answer, so the endpoint does not reveal other users' transactions.
            var ownedTransactions = await _transactionRepository.FindAsync(t => transactionIds.Contains(t.Id) && t.UserId == currentUserId);
            if (ownedTransactions.Count() != transactionIds.Count)
            {
                return NotFound("Transactions not found.");
            }

            await _transactionRepository.UpdateCategoryForTransactionsAsync(request.CategoryId, transactionIds, currentUserId);
            return NoContent();
        }
    }
}