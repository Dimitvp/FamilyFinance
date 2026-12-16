namespace FamilyFinance.Application.Sync;

/// <summary>Tells when this device logged changes of its own: there is something to send to the family.</summary>
public interface ILocalChangeNotifier
{
    event EventHandler? ChangesLogged;
}
