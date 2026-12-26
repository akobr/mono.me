namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// Why lines are a change that are equal but for the names a test generates in every run. Name: another one of two names
// stands there, such as the row of the other key. Order: the same names stand there in another order, as in a list that
// is sorted by them, which is no change of the product.
public enum OutputChangeReason
{
    Name,
    Order,
}
