using Domain.Categories;

namespace Tests.Data.Categories;

public static class CategoriesTestData
{
    public static Category Create(string name) => Category.New(CategoryId.New(), name);
}
