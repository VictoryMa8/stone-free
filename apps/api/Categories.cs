
namespace StoneFree;

internal static class Categories
{
    /// <summary>
    /// Starting categories for a new workspace, mapped from Plaid's personal finance categories.
    /// https://plaid.com/documents/transactions-personal-finance-category-taxonomy.csv
    /// </summary>
    private static readonly (string Name, string Color, string Icon, string Kind, string[] Plaid)[] Defaults =
    [
        ("Groceries", "ultramarine", "i-lucide-shopping-basket", "expense", ["FOOD_AND_DRINK_GROCERIES"]),
        ("Dining", "poppy", "i-lucide-utensils", "expense", ["FOOD_AND_DRINK"]),
        ("Shopping", "plum", "i-lucide-shopping-bag", "expense", ["GENERAL_MERCHANDISE", "HOME_IMPROVEMENT"]),
        ("Bills & Utilities", "teal", "i-lucide-receipt-text", "expense", ["RENT_AND_UTILITIES", "LOAN_PAYMENTS"]),
        ("Transportation", "ochre", "i-lucide-car-front", "expense", ["TRANSPORTATION"]),
        ("Travel", "slate", "i-lucide-plane", "expense", ["TRAVEL"]),
        ("Entertainment", "rose", "i-lucide-clapperboard", "expense", ["ENTERTAINMENT"]),
        ("Health & Personal Care", "moss", "i-lucide-heart-pulse", "expense", ["MEDICAL", "PERSONAL_CARE"]),
        ("Services & Fees", "slate", "i-lucide-wrench", "expense", ["GENERAL_SERVICES", "GOVERNMENT_AND_NON_PROFIT", "BANK_FEES"]),
        ("Income", "moss", "i-lucide-banknote", "income", ["INCOME"]),
        ("Transfers", "slate", "i-lucide-arrow-left-right", "transfer",
            ["TRANSFER_IN", "TRANSFER_OUT", "LOAN_PAYMENTS_CREDIT_CARD_PAYMENT"]),
    ];

    public static async Task Seed(Database database, Guid workspace)
    {
        for (var index = 0; index < Defaults.Length; index++)
        {
            var (name, color, icon, kind, plaid) = Defaults[index];
            await database.ExecuteAsync("""
                insert into stone_free.categories (workspace_id, name, color, icon, kind, plaid_categories, sort_order)
                values (@0, @1, @2, @3, @4, string_to_array(@5, ','), @6)
                """, workspace, name, color, icon, kind, string.Join(',', plaid), index);
        }
    }
}
