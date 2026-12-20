using System.Collections.ObjectModel;
using System.IO;
using Microsoft.Data.Sqlite;
using System.Windows;
using System.Windows.Controls;

namespace MyProjec_two;

public partial class MainWindow : Window
{
    private readonly string _connectionString;
    private readonly ObservableCollection<TaskItem> _tasks = [];
    private readonly ObservableCollection<UserItem> _users = [];
    private readonly ObservableCollection<UserItem> _coExecutors = [];
    private readonly ObservableCollection<UserItem> _watchers = [];

    public MainWindow()
    {
        InitializeComponent();
        var dbPath = Path.Combine(AppContext.BaseDirectory, "top_workspace.db");
        _connectionString = new SqliteConnectionStringBuilder { DataSource = dbPath, ForeignKeys = true }.ToString();
        TasksList.ItemsSource = _tasks;
        UsersCombo.ItemsSource = _users;
        CoExecutorsList.ItemsSource = _coExecutors;
        WatchersList.ItemsSource = _watchers;
        CoExecutorCombo.ItemsSource = _users;
        WatcherCombo.ItemsSource = _users;
        try { LoadData(); }
        catch (Exception ex) { MessageBox.Show($"Не удалось открыть базу данных:\n{ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void LoadData()
    {
        using var connection = OpenConnection();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT id, title, COALESCE(primary_assignee_id, 0) FROM tasks ORDER BY id";
            using var reader = command.ExecuteReader();
            while (reader.Read()) _tasks.Add(new TaskItem(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT id, full_name FROM users WHERE status = 'active' ORDER BY full_name";
            using var reader = command.ExecuteReader();
            while (reader.Read()) _users.Add(new UserItem(reader.GetInt64(0), reader.GetString(1)));
        }
        if (_tasks.Count == 0) CurrentAssigneeText.Text = "В базе пока нет задач.";
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_keys = ON;";
        command.ExecuteNonQuery();
        return connection;
    }

    private void TasksList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TasksList.SelectedItem is not TaskItem task) return;
        SelectedTaskText.Text = $"#{task.Id} · {task.Title}";
        var current = _users.FirstOrDefault(u => u.Id == task.AssigneeId);
        UsersCombo.SelectedItem = current;
        CurrentAssigneeText.Text = current is null ? "Исполнитель пока не назначен." : $"Назначен: {current.FullName}";
        _coExecutors.Clear();
        _watchers.Clear();
        try
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT user_id, participant_role FROM task_participants WHERE task_id = $taskId AND participant_role IN ('co_executor', 'watcher')";
            command.Parameters.AddWithValue("$taskId", task.Id);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var userId = reader.GetInt64(0);
                if (reader.GetString(1) == "co_executor")
                {
                    var user = _users.FirstOrDefault(u => u.Id == userId);
                    if (user is not null) _coExecutors.Add(user);
                }
                else
                {
                    var user = _users.FirstOrDefault(u => u.Id == userId);
                    if (user is not null) _watchers.Add(user);
                }
            }
        }
        catch (Exception ex) { MessageBox.Show($"Не удалось загрузить участников задачи:\n{ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (TasksList.SelectedItem is not TaskItem task)
        {
            MessageBox.Show("Сначала выберите задачу.", "Назначение исполнителя", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (UsersCombo.SelectedItem is not UserItem user)
        {
            MessageBox.Show("Выберите активного пользователя.", "Назначение исполнителя", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (_coExecutors.Any(u => u.Id == user.Id) || _watchers.Any(u => u.Id == user.Id))
        {
            MessageBox.Show("Основной исполнитель не может одновременно быть соисполнителем или наблюдателем.", "Проверьте участников", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            using var connection = OpenConnection();
            using var transaction = connection.BeginTransaction();
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "DELETE FROM task_participants WHERE task_id = $taskId AND participant_role = 'primary'";
                command.Parameters.AddWithValue("$taskId", task.Id);
                command.ExecuteNonQuery();
            }
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "INSERT INTO task_participants(task_id, user_id, participant_role, contribution_pct) VALUES($taskId, $userId, 'primary', NULL)";
                command.Parameters.AddWithValue("$taskId", task.Id);
                command.Parameters.AddWithValue("$userId", user.Id);
                command.ExecuteNonQuery();
            }
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "UPDATE tasks SET primary_assignee_id = $userId, updated_at = datetime('now') WHERE id = $taskId";
                command.Parameters.AddWithValue("$taskId", task.Id);
                command.Parameters.AddWithValue("$userId", user.Id);
                command.ExecuteNonQuery();
            }
            transaction.Commit();
            task.AssigneeId = user.Id;
            CurrentAssigneeText.Text = $"Назначен: {user.FullName}";
            MessageBox.Show("Основной исполнитель сохранён.", "Готово", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (SqliteException ex)
        {
            MessageBox.Show($"База данных отклонила назначение:\n{ex.Message}", "Ошибка сохранения", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось сохранить назначение:\n{ex.Message}", "Ошибка сохранения", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SaveParticipants_Click(object sender, RoutedEventArgs e)
    {
        if (TasksList.SelectedItem is not TaskItem task)
        {
            MessageBox.Show("Сначала выберите задачу.", "Участники задачи", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var coExecutors = _coExecutors.ToList();
        var watchers = _watchers.ToList();
        var primaryId = (UsersCombo.SelectedItem as UserItem)?.Id ?? task.AssigneeId;
        if (coExecutors.Any(u => u.Id == primaryId) || watchers.Any(u => u.Id == primaryId))
        {
            MessageBox.Show("Основной исполнитель не может одновременно быть соисполнителем или наблюдателем.", "Проверьте участников", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var duplicates = coExecutors.Select(u => u.Id).Intersect(watchers.Select(u => u.Id)).Any();
        if (duplicates)
        {
            MessageBox.Show("Один пользователь не может одновременно быть соисполнителем и наблюдателем.", "Проверьте участников", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            using var connection = OpenConnection();
            using var transaction = connection.BeginTransaction();
            using (var delete = connection.CreateCommand())
            {
                delete.Transaction = transaction;
                delete.CommandText = "DELETE FROM task_participants WHERE task_id = $taskId AND participant_role IN ('co_executor', 'watcher')";
                delete.Parameters.AddWithValue("$taskId", task.Id);
                delete.ExecuteNonQuery();
            }
            foreach (var (user, role) in coExecutors.Select(u => (u, "co_executor")).Concat(watchers.Select(u => (u, "watcher"))))
            {
                using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = "INSERT INTO task_participants(task_id, user_id, participant_role, contribution_pct) VALUES($taskId, $userId, $role, NULL)";
                insert.Parameters.AddWithValue("$taskId", task.Id);
                insert.Parameters.AddWithValue("$userId", user.Id);
                insert.Parameters.AddWithValue("$role", role);
                insert.ExecuteNonQuery();
            }
            transaction.Commit();
            MessageBox.Show($"Сохранено. Соисполнителей: {coExecutors.Count}; наблюдателей: {watchers.Count}.", "Готово", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { MessageBox.Show($"Не удалось сохранить участников:\n{ex.Message}", "Ошибка сохранения", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void AddCoExecutor_Click(object sender, RoutedEventArgs e) => AddParticipant(CoExecutorCombo, _coExecutors);
    private void AddWatcher_Click(object sender, RoutedEventArgs e) => AddParticipant(WatcherCombo, _watchers);
    private void RemoveCoExecutor_Click(object sender, RoutedEventArgs e) => RemoveParticipant(CoExecutorsList, _coExecutors);
    private void RemoveWatcher_Click(object sender, RoutedEventArgs e) => RemoveParticipant(WatchersList, _watchers);

    private void AddParticipant(ComboBox combo, ObservableCollection<UserItem> list)
    {
        if (combo.SelectedItem is not UserItem user)
        {
            MessageBox.Show("Выберите пользователя из списка.", "Участники задачи", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var primaryId = (UsersCombo.SelectedItem as UserItem)?.Id ?? (TasksList.SelectedItem as TaskItem)?.AssigneeId ?? 0;
        if (primaryId == user.Id)
        {
            MessageBox.Show("Основной исполнитель не может одновременно быть соисполнителем или наблюдателем.", "Проверьте участников", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var otherList = ReferenceEquals(list, _coExecutors) ? _watchers : _coExecutors;
        if (list.Any(u => u.Id == user.Id) || otherList.Any(u => u.Id == user.Id))
        {
            MessageBox.Show("Этот пользователь уже добавлен в участники задачи.", "Участники задачи", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        list.Add(user);
    }

    private static void RemoveParticipant(ListBox listBox, ObservableCollection<UserItem> list)
    {
        if (listBox.SelectedItem is UserItem user) list.Remove(user);
    }

    private sealed class TaskItem(long id, string title, long assigneeId)
    {
        public long Id { get; } = id;
        public string Title { get; } = title;
        public long AssigneeId { get; set; } = assigneeId;
        public string Display => $"#{Id}  {Title}";
    }

    private sealed record UserItem(long Id, string FullName);

}
